using Fantasy.Network;
using Fantasy.Network.Message;
using Fantasy.Serialize;
using Fantasy.Stream;
using Fantasy.Tasks;
using CallerContext = System.Threading.SynchronizationContext;
// ReSharper disable InvertIf
// ReSharper disable PossibleNullReferenceException

// ReSharper disable AsyncVoidLambda

namespace Fantasy;

public sealed partial class Session : IDisposable
{
    private INetwork _network;
    
    private uint _rpcId;
    private long _lastReceiveTime;
    
    internal readonly Dictionary<long, (FTask<IResponse> Task, CallerContext Context)> Callback = new();
    
    public long Id { get; private set; }
    
    internal SynchronizationContext Context { get; set; }
    
    /// <summary>
    /// On / Off 注册的推送监听表
    /// </summary>
    internal MessageListener MessageListener;

    /// <summary>
    /// 消息调度器
    /// </summary>
    private ClientMessageScheduler _messageScheduler;
    
    /// <summary>
    /// ProtoBuf序列化器
    /// </summary>
    public ProtoBufSerialize ProtoBufSerialize { get; private set; }
    
    /// <summary>
    /// 消息分发器
    /// </summary>
    public MessageDispatcher MessageDispatcher { get; private set; }
    
    public bool IsDisposed => Id == 0;

    /// <summary>
    /// Session 断开后触发一次，此时 Session 已经释放（IsDisposed 为 true）。
    /// 回调在调用 Session.Connect 时所在的 SynchronizationContext 上执行；没有的话在 Client 线程上执行。
    /// </summary>
    public event Action<Session, SessionDisconnectReason> Disconnected;

    /// <summary>
    /// 所有 Session 发出消息前触发（Send 和 Call），用于统一打印日志。回调在 Session 的线程上执行，不会切回调用方线程。
    /// 回调返回后消息可能被回收，不要在回调之外持有它。
    /// </summary>
    public static event Action<Session, IMessage> MessageSending;

    /// <summary>
    /// 所有 Session 收到消息（推送和 RPC 回应）并反序列化后、交给处理器前触发，同样在 Session 的线程上执行。
    /// 没人处理的推送不会反序列化，也不会触发。
    /// </summary>
    public static event Action<Session, IMessage> MessageReceived;

    // 没人订阅时只有一次静态字段判空，没有分配。
    private void RaiseMessageSending(IMessage message) => Raise(MessageSending, message);
    internal void RaiseMessageReceived(IMessage message) => Raise(MessageReceived, message);

    private void Raise(Action<Session, IMessage> handlers, IMessage message)
    {
        if (handlers == null)
        {
            return;
        }

        try
        {
            handlers(this, message);
        }
        catch (Exception e)
        {
            // 日志回调的异常不能影响消息收发。
            Log.Error(e);
        }
    }

    private CallerContext _connectCaller;
    private SessionDisconnectReason _disconnectReason;

    /// <summary>
    /// 带原因的断开，只记录第一个非 Local 的原因。
    /// </summary>
    internal void Dispose(SessionDisconnectReason reason)
    {
        if (_disconnectReason == SessionDisconnectReason.Local)
        {
            _disconnectReason = reason;
        }

        Dispose();
    }

    private int _heartbeatTimeout;

    // 心跳只有包头：服务器只看协议类型，不解析包体。只构造一次，所有 Session 共用。
    private static readonly byte[] PingPacket = CreatePingPacket();

    private static byte[] CreatePingPacket()
    {
        var packet = new byte[Packet.PacketHeadLength];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(packet, -1);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(Packet.PacketLength), OpCode.PingRequest);
        return packet;
    }

    /// <summary>
    /// Session 上下文中的计时器，只能在 Session 上下文中使用。
    /// </summary>
    internal readonly SessionTimerScheduler TimerScheduler = new();

    // 握手请求只有包头：客户端的协议版本放在 RpcId 的位置上。只构造一次，所有 Session 共用。
    private static readonly byte[] HandshakePacket = CreateHandshakePacket();

    private static byte[] CreateHandshakePacket()
    {
        var packet = new byte[Packet.PacketHeadLength];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(packet, -1);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(Packet.PacketLength), OpCode.HandshakeRequest);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(Packet.RpcIdLocation), Packet.ProtocolVersion);
        return packet;
    }

    // 握手还没有结果时不为 null。Session 上下文（收到响应、超时）和 Client 线程（断开）都会结束它，谁先取走谁生效。
    private TaskCompletionSource<uint> _handshake;

    /// <summary>
    /// 发送握手请求，返回服务器的协议版本。超时、或者握手完成前连接断开时抛出异常。
    /// </summary>
    private Task<uint> Handshake(int timeout)
    {
        var completion = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref _handshake, completion);

        // 计时器和发送都只能在 Session 上下文中操作。
        Context.Post(() =>
        {
            if (IsDisposed || _network == null)
            {
                FailHandshake(new ObjectDisposedException(nameof(Session)));
                return;
            }

            if (timeout > 0)
            {
                // 握手成功后这个计时器仍会触发一次，那时已经没有等待中的握手，什么也不会发生。
                TimerScheduler.OnceTimer(timeout, () => FailHandshake(new TimeoutException($"握手超时：等待 {timeout}ms")));
            }

            var packStream = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
            packStream.Write(HandshakePacket, 0, HandshakePacket.Length);
            _network.Send(packStream);
        });

        return completion.Task;
    }

    /// <summary>
    /// 收到服务器的握手响应。
    /// </summary>
    internal void OnHandshakeResponse(uint serverVersion)
    {
        Interlocked.Exchange(ref _handshake, null)?.TrySetResult(serverVersion);
    }

    private void FailHandshake(Exception error)
    {
        Interlocked.Exchange(ref _handshake, null)?.TrySetException(error);
    }

    /// <summary>
    /// 开始定时发送心跳。interval 小于等于 0 时不发送；timeout 小于等于 0 时只发送、不检测超时。
    /// </summary>
    private void StartHeartbeat(int interval, int timeout)
    {
        if (interval <= 0)
        {
            return;
        }

        _heartbeatTimeout = timeout;
        // 计时器只能在 Session 上下文中操作，投递过去再创建；之后心跳直接在 Session 上下文中触发。
        Context.Post(() =>
        {
            _lastReceiveTime = Environment.TickCount64;
            TimerScheduler.RepeatedTimer(interval, OnHeartbeat);
        });
    }

    private void OnHeartbeat()
    {
        if (IsDisposed || _network == null)
        {
            return;
        }

        // 用单调时钟计时，修改系统时间不会误判超时。
        if (_heartbeatTimeout > 0 && Environment.TickCount64 - _lastReceiveTime > _heartbeatTimeout)
        {
            Dispose(SessionDisconnectReason.HeartbeatTimeout);
            return;
        }

        // 流发送完会被网络层归还到池里，不能缓存流本身，所以缓存的是包的内容。
        var packStream = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
        packStream.Write(PingPacket, 0, PingPacket.Length);
        _network.Send(packStream);
    }

    private void RaiseDisconnected()
    {
        var handlers = Disconnected;

        if (handlers == null)
        {
            return;
        }

        Disconnected = null;

        if (_connectCaller == null || ReferenceEquals(_connectCaller, CallerContext.Current))
        {
            InvokeDisconnected(handlers);
            return;
        }

        _connectCaller.Post(static state =>
        {
            var (session, list) = ((Session, Action<Session, SessionDisconnectReason>))state;
            session.InvokeDisconnected(list);
        }, (this, handlers));
    }

    private void InvokeDisconnected(Action<Session, SessionDisconnectReason> handlers)
    {
        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action<Session, SessionDisconnectReason>)handler)(this, _disconnectReason);
            }
            catch (Exception e)
            {
                // 用户回调的异常不能影响其他回调和清理流程。
                Log.Error(e);
            }
        }
    }
    
    internal void OnReceive(NetworkPackStream receivePackStream)
    {
        if (IsDisposed)
        {
            receivePackStream.Return();
            return;
        }
        
        _lastReceiveTime = Environment.TickCount64;

        try
        {
            _messageScheduler.Scheduler(receivePackStream);
        }
        catch (Exception e)
        {
            // 如果解析失败，只有一种可能，那就是有人恶意发包。
            // 所以这里强制关闭了当前连接。不让对方一直发包。
            Log.Error(e);
            Dispose(SessionDisconnectReason.ProtocolError);
        }
    }

    /// <summary>
    /// 监听服务器在这个 Session 上推送的消息，不用写 Message&lt;T&gt; 子类；和 Message&lt;T&gt; 处理器可以同时存在。可以在任意线程调用，返回后立即生效。
    /// 回调和 Message&lt;T&gt;.Run 一样在 Session 的线程上执行，不会切回调用 On 的线程。
    /// 消息在回调返回后会被回收，不要在回调之外持有它。Session 释放时监听自动清空，重连得到的新 Session 需要重新注册。
    /// </summary>
    public void On<T>(Action<Session, T> handler) where T : IMessage, new()
    {
        MessageListener?.Add(handler);
    }

    /// <summary>
    /// 取消 <see cref="On{T}"/> 注册的监听。可以在任意线程调用；正在执行中的那一次回调不会被打断。
    /// </summary>
    public void Off<T>(Action<Session, T> handler) where T : IMessage, new()
    {
        MessageListener?.Remove(handler);
    }

    /// <summary>
    /// 发送一个消息
    /// </summary>
    /// <param name="message">消息的实例</param>
    /// <param name="rpcId">如果是RPC消息需要传递一个RPCId</param>
    /// <typeparam name="T"></typeparam>
    public void Send<T>(T message, uint rpcId = 0) where T : IMessage
    {
        if (!Context.PostPooled(
                static s => s.Session.SendOnContext(s.Message, s.RpcId),
                (Session: this, Message: message, RpcId: rpcId)) && message.AutoReturn)
        {
            message.Dispose();
        }
    }

    private void SendOnContext<T>(T message, uint rpcId) where T : IMessage
    {
        if (Context.IsClosed || IsDisposed)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }
            return;
        }
        
        RaiseMessageSending(message);
        _network.Send(rpcId, message);
    }

    public FTask<IResponse> Call<T>(T request) where T : IRequest
    {
        var task = FTask<IResponse>.Create();

        if (!Context.PostPooled(
                static s => s.Session.CallOnContext(s.Request, s.Task, s.Caller),
                (Session: this, Request: request, Task: task, Caller: CallerContext.Current)))
        {
            if (request.AutoReturn)
            {
                request.Dispose();
            }
            
            task.SetException(new ObjectDisposedException(nameof(Session)));
        }

        return task;
    }

    private void CallOnContext<T>(T request, FTask<IResponse> task, CallerContext caller) where T : IRequest
    {
        if (Context.IsClosed || IsDisposed)
        {
            if (request.AutoReturn)
            {
                request.Dispose();
            }
            FailCall(task, caller, new ObjectDisposedException(nameof(Session)));
            return;
        }
        
        var rpcId = ++_rpcId;
        Callback.Add(rpcId, (task, caller));
        RaiseMessageSending(request);
        
        try
        {
            _network.Send(rpcId, request);
        }
        catch (Exception error)
        {
            Callback.Remove(rpcId);
            FailCall(task, caller, error);
            Log.Error(error);
        }
    }
    
    private static void FailCall(FTask<IResponse> task, CallerContext caller, Exception error)
    {
        if (caller == null)
        {
            // 调用方没有同步上下文：放到线程池上继续，理由见 ClientMessageScheduler 里响应的处理。
            ThreadPool.UnsafeQueueUserWorkItem(static s =>
            {
                try
                {
                    s.Task.SetException(s.Error);
                }
                catch (Exception e)
                {
                    Log.Error(e);
                }
            }, (Task: task, Error: error), false);
            return;
        }

        if (ReferenceEquals(caller, CallerContext.Current))
        {
            task.SetException(error);
            return;
        }

        caller.PostPooled(
            static s => s.Task.SetException(s.Error),
            (Task: task, Error: error));
    }
}
