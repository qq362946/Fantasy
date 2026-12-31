using Fantasy.Exceptions;
using Fantasy.Network;
using Fantasy.Network.KCP;
using Fantasy.Network.Message;

// ReSharper disable AsyncVoidLambda

namespace Fantasy;

public sealed partial class Session
{
    private static long _idCounter;
    private static readonly Dictionary<long, Session> Sessions = new();
    
    private Session()
    {
        while (true)
        {
            if (Sessions.ContainsKey(++_idCounter))
            {
                continue;
            }

            Id = _idCounter;
            return;
        }
    }
    
    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        var context = Client.Context;
        if (context == null || context.IsClosed)
        {
            // Client 可能在上面的状态检查之后完成了清理。
            ObjectDisposedException.ThrowIf(!IsDisposed, typeof(Client));
            return;
        }

        context.Post(async () =>
        {
            try { await DisposeOnClientAsync(); }
            catch (Exception error) { Log.Error(error); }
        });
    }

    private Task _contextLoop;
    private Task _disposeTask;

    // 只从 Client 上下文调用；关闭单个连接和关闭整个客户端共用同一清理任务。
    private Task DisposeOnClientAsync()
    {
        return IsDisposed ? Task.CompletedTask : _disposeTask ??= DisposeCoreAsync();
    }

    private async Task DisposeCoreAsync()
    {
        var id = Id;
        try
        {
            Context?.Close();
            if (_contextLoop != null)
            {
                await _contextLoop;
            }
        }
        finally
        {
            try
            {
                _network?.Dispose();
            }
            finally
            {
                _network = null;
                Id = 0;
                Sessions.Remove(id);
                // 释放监听者引用的对象。
                MessageListener?.Clear();
                FailHandshake(new ObjectDisposedException(nameof(Session), "握手完成前连接已断开。"));
                RaiseDisconnected();

                ProtoBufSerialize = null;
                MessageDispatcher = null;
                MessageListener = null;
                _messageScheduler = null;
            }
        }
    }

    /// <summary>
    /// 创建独立的 Session 并建立连接。
    /// </summary>
    /// <param name="remoteAddress">服务器地址。</param>
    /// <param name="networkProtocolType">网络协议。</param>
    /// <param name="connectTimeout">连接超时时间（毫秒）。</param>
    /// <param name="heartbeatInterval">心跳发送间隔（毫秒），要小于服务器的空闲超时时间（默认8000）；小于等于0时不发送心跳。</param>
    /// <param name="heartbeatTimeout">超过这么久（毫秒）没有收到服务器的任何数据就断开，原因为 HeartbeatTimeout；小于等于0时不检测。</param>
    public static async Task<Session> Connect(string remoteAddress, NetworkProtocolType networkProtocolType, int connectTimeout = 5000, int heartbeatInterval = 2000, int heartbeatTimeout = 8000)
    {
        var context = Client.Context;
        ObjectDisposedException.ThrowIf(context == null || context.IsClosed || Client.IsClosing, typeof(Client));
        var taskCompletionSource = new TaskCompletionSource<Session>(TaskCreationOptions.RunContinuationsAsynchronously);
        var connectCaller = System.Threading.SynchronizationContext.Current;

        context.Post(async () =>
        {
            var session = new Session { _connectCaller = connectCaller };

            try
            {
                ObjectDisposedException.ThrowIf(Client.IsClosing, typeof(Client));
                
                Sessions.Add(session.Id, session);
                session.Context = new SynchronizationContext
                {
                    OnDrained = session.FailPendingCalls,
                    OnTick = session.TimerScheduler.Update,
                };
                session._contextLoop = session.Context.RunOnThreadPoolAsync();

                await Client.InitializeProtocolTablesAsync();
                ObjectDisposedException.ThrowIf(Client.IsClosing || session.Context.IsClosed || session.IsDisposed, typeof(Client));
                session.ProtoBufSerialize = Client.ProtoBufSerialize;
                session.MessageDispatcher = Client.MessageDispatcher;
                session.MessageListener = new MessageListener(session);
                session._messageScheduler = new ClientMessageScheduler(session);
                
                switch (networkProtocolType)
                {
                    case NetworkProtocolType.TCP:
                    {
                        session._network = new TCPClientNetwork(session, session.Context);
                        break;
                    }
                    case NetworkProtocolType.KCP:
                    {
                        session._network = new KCPClientNetwork(session, session.Context);
                        break;
                    }
                    case NetworkProtocolType.WebSocket:
                    {
                        session._network = new WebSocketClientNetwork(session, session.Context);
                        break;
                    }
                    default:
                    {
                        throw new NotSupportedException($"Unsupported network protocol: {networkProtocolType}.");
                    }
                }
                
                await session._network.Connect(remoteAddress, connectTimeout);
                ObjectDisposedException.ThrowIf(context.IsClosed || Client.IsClosing || session.Context.IsClosed || session.IsDisposed, typeof(Client));

                // 核对协议版本：一致之后才开始心跳，并把 Session 交给调用方。
                var serverVersion = await session.Handshake(connectTimeout);
                if (serverVersion != Packet.ProtocolVersion)
                {
                    throw new ProtocolVersionMismatchException(Packet.ProtocolVersion, serverVersion);
                }

                ObjectDisposedException.ThrowIf(context.IsClosed || Client.IsClosing || session.Context.IsClosed || session.IsDisposed, typeof(Client));
                session.StartHeartbeat(heartbeatInterval, heartbeatTimeout);
                taskCompletionSource.SetResult(session);
            }
            catch (Exception e)
            {
                // 走到这里时可能已经在 Session 上下文上了：网络层在那里完成连接结果，FTask 不会切回 Client 上下文。
                // 清理会关掉 Session 上下文，必须回到 Client 上下文再做，否则 await 之后的代码没有地方执行，调用方永远等不到结果。
                context.Post(async () =>
                {
                    try
                    {
                        await session.DisposeOnClientAsync();
                        taskCompletionSource.TrySetException(e);
                    }
                    catch (Exception cleanupException)
                    {
                        taskCompletionSource.TrySetException(new AggregateException(e, cleanupException));
                    }
                });
            }
        });
        
        if (await Task.WhenAny(taskCompletionSource.Task, context.Closed).ConfigureAwait(false) == context.Closed)
        {
            throw new ObjectDisposedException(nameof(Client));
        }
        
        return await taskCompletionSource.Task.ConfigureAwait(false);
    }
    
    public static async Task CloseAll()
    {
        var context = Client.Context;
        ObjectDisposedException.ThrowIf(context == null || context.IsClosed, typeof(Client));
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        
        context.Post(async () =>
        {
            try
            {
                await Task.WhenAll(Sessions.Values.ToArray().Select(session => session.DisposeOnClientAsync()));
                completion.TrySetResult();
            }
            catch (Exception e)
            {
                completion.TrySetException(e);
            }
        });

        if (await Task.WhenAny(completion.Task, context.Closed).ConfigureAwait(false) == context.Closed)
        {
            throw new ObjectDisposedException(nameof(Client));
        }
        await completion.Task.ConfigureAwait(false);
    }

    internal void FailPendingCalls()
    {
        var pending = Callback.Values.ToArray();
        Callback.Clear();

        foreach (var (task, caller) in pending)
        {
            try
            {
                FailCall(task, caller, new ObjectDisposedException(nameof(Session)));
            }
            catch (Exception error)
            {
                Log.Error(error);
            }
        }
    }
}