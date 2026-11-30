using Fantasy.Exceptions;
using Fantasy.Network;
using Fantasy.Network.KCP;
using Fantasy.Network.Message;
using Fantasy.Serialize;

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

        context.Post(() =>
        {
            if (IsDisposed)
            {
                return;
            }
            
            var id = Id;
            ThreadScheduler.Remove(this);
            DisposeCore();
            Sessions.Remove(id);
        });
    }
    
    private void DisposeCore()
    {
        if (_network != null)
        {
            _network.Dispose();
            _network = null;
        }

        ThreadScheduler.Remove(this);
        Id = 0;
        // 还在握手就断开了：不认识握手协议的旧服务器会直接关闭连接。
        FailHandshake(new ObjectDisposedException(nameof(Session), "握手完成前连接已断开，服务器可能不支持协议版本握手。"));
        RaiseDisconnected();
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
                ThreadScheduler.Add(session);

                // 初始化 protobuf 序列化器
                session.ProtoBufSerialize = await new ProtoBufSerialize().Initialize(session);
                // 初始化 网络消息分发器
                session.MessageDispatcher = await new MessageDispatcher().Initialize(session);
                // 初始化消息调度器
                session.MessageScheduler = new ClientMessageScheduler(session);
                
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
                ObjectDisposedException.ThrowIf(context.IsClosed || Client.IsClosing || session.IsDisposed, typeof(Client));

                // 核对协议版本：一致之后才开始心跳，并把 Session 交给调用方。
                var serverVersion = await session.Handshake(connectTimeout);
                if (serverVersion != Packet.ProtocolVersion)
                {
                    throw new ProtocolVersionMismatchException(Packet.ProtocolVersion, serverVersion);
                }

                ObjectDisposedException.ThrowIf(context.IsClosed || Client.IsClosing || session.IsDisposed, typeof(Client));
                session.StartHeartbeat(heartbeatInterval, heartbeatTimeout);
                taskCompletionSource.SetResult(session);
            }
            catch (Exception e)
            {
                try
                {
                    Sessions.Remove(session.Id);
                    session._network?.Dispose();
                    taskCompletionSource.TrySetException(e);
                }
                catch (Exception cleanupException)
                {
                    taskCompletionSource.TrySetException(new AggregateException(e, cleanupException));
                }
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
        
        context.Post(() =>
        {
            try
            {
                foreach (var (id, session) in Sessions.ToArray())
                {
                    // 等 Session 线程退出后，在 Client 线程完成资源清理。
                    ThreadScheduler.Remove(session);
                    session.DisposeCore();
                    Sessions.Remove(id);
                }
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