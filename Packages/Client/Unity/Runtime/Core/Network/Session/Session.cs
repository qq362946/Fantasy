using System;
using System.Collections.Generic;
using Fantasy.Network;
using Fantasy.Network.Message;
using Fantasy.Serialize;
using Fantasy.Stream;
using Fantasy.Tasks;
// ReSharper disable InvertIf
// ReSharper disable PossibleNullReferenceException
// ReSharper disable AsyncVoidLambda

namespace Fantasy
{
    public sealed partial class Session : IDisposable
    {
        private INetwork _network;
    
        private uint _rpcId;
        private long _lastReceiveTime;
        private int _heartbeatTimeout;
        public long LastReceiveTime => _lastReceiveTime;
        public int HeartbeatTimeout => _heartbeatTimeout;
        
        private static readonly byte[] PingPacket = CreatePingPacket();
        public readonly Dictionary<long, FTask<IResponse>> Callback = new();
        
        public long Id { get; private set; }
        
        // 以下供 Inspector 显示用。
        public string RemoteAddress { get; private set; }
        
        /// <summary>
        /// 消息分发器
        /// </summary>
        internal MessageDispatcher MessageDispatcher;
    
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
    
        public bool IsDisposed => Id == 0;

        private SessionDisconnectReason _disconnectReason;
        
        /// <summary>
        /// Session 断开后触发一次，此时 Session 已经释放（IsDisposed 为 true）。
        /// </summary>
        public event Action<Session, SessionDisconnectReason> Disconnected;
        
        /// <summary>
        /// 所有 Session 发出消息前触发（Send 和 Call），用于统一打印日志。回调返回后消息可能被回收，不要在回调之外持有它。
        /// </summary>
        public static event Action<Session, IMessage> MessageSending;

        /// <summary>
        /// 所有 Session 收到消息（推送和 RPC 回应）并反序列化后、交给处理器前触发。没人处理的推送不会反序列化，也不会触发。
        /// </summary>
        public static event Action<Session, IMessage> MessageReceived;
        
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

        #region Heartbeat

        private const int PingSampleCount = 4;
        private readonly int[] _pingSamples = new int[PingSampleCount];
        private int _pingSampleIndex;
        private int _pingSampleSize;
        private int _pingSampleTotal;
        private uint _pingId;
        private long _pingSentAt;
        private bool _pingPending;

        /// <summary>Estimated one-way latency in milliseconds, averaged over the last four heartbeats.</summary>
        public int PingMilliseconds { get; private set; }

        private static byte[] CreatePingPacket()
        {
            var packet = new byte[Packet.PacketHeadLength];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(packet, -1);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(Packet.PacketLength), OpCode.PingRequest);
            return packet;
        }

        /// <summary>
        /// 开始定时发送心跳。interval 小于等于 0 时不发送；timeout 小于等于 0 时只发送、不检测超时。
        /// </summary>
        private long _heartbeatTimerId;

        private void StartHeartbeat(int interval, int timeout)
        {
            if (interval <= 0)
            {
                return;
            }

            _heartbeatTimeout = timeout;
            _lastReceiveTime = Helper.TimeHelper.TickCount64;
            _heartbeatTimerId = Client.TimerScheduler.RepeatedTimer(interval, OnHeartbeat);
        }

        private void OnHeartbeat()
        {
            if (IsDisposed || _network == null)
            {
                // Session 释放后计时器还在，在这里删掉，避免每个断开过的连接都留下一个计时器。
                Client.TimerScheduler.Remove(_heartbeatTimerId);
                return;
            }

            // 用单调时钟计时，修改系统时间不会误判超时。
            if (_heartbeatTimeout > 0 && Helper.TimeHelper.TickCount64 - _lastReceiveTime > _heartbeatTimeout)
            {
                Dispose(SessionDisconnectReason.HeartbeatTimeout);
                return;
            }

            // 流发送完会被网络层归还到池里，不能缓存流本身，所以缓存的是包的内容。
            var packStream = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
            packStream.Write(PingPacket, 0, PingPacket.Length);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(
                packStream.GetBuffer().AsSpan(Packet.RpcIdLocation), ++_pingId);
            _pingSentAt = Helper.TimeHelper.TickCount64;
            _pingPending = true;
            _network.Send(packStream);
        }

        internal void OnPingResponse(uint pingId)
        {
            if (!_pingPending || pingId != _pingId)
            {
                return;
            }

            _pingPending = false;
            var sample = (int)((Helper.TimeHelper.TickCount64 - _pingSentAt) / 2);
            _pingSampleTotal += sample - _pingSamples[_pingSampleIndex];
            _pingSamples[_pingSampleIndex] = sample;
            _pingSampleIndex = (_pingSampleIndex + 1) % PingSampleCount;
            _pingSampleSize = Math.Min(_pingSampleSize + 1, PingSampleCount);
            PingMilliseconds = _pingSampleTotal / _pingSampleSize;
        }

        #endregion

        #region Handshake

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

        // 握手还没有结果时不为 null。
        private System.Threading.Tasks.TaskCompletionSource<uint> _handshake;
        private long _handshakeTimerId;

        /// <summary>
        /// 发送握手请求，返回服务器的协议版本。超时、或者握手完成前连接断开时抛出异常。
        /// </summary>
        private System.Threading.Tasks.Task<uint> Handshake(int timeout)
        {
            // 结果在收包的过程中产生，等待方的后续代码推迟到之后再执行，不插在收包中间。
            var completion = new System.Threading.Tasks.TaskCompletionSource<uint>(
                System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
            _handshake = completion;

            if (timeout > 0)
            {
                _handshakeTimerId = Client.TimerScheduler.OnceTimer(timeout, () =>
                {
                    _handshakeTimerId = 0;
                    FailHandshake(new TimeoutException($"握手超时：等待 {timeout}ms"));
                });
            }

            var packStream = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
            packStream.Write(HandshakePacket, 0, HandshakePacket.Length);
            _network.Send(packStream);
            return completion.Task;
        }

        /// <summary>
        /// 收到服务器的握手响应。
        /// </summary>
        internal void OnHandshakeResponse(uint serverVersion)
        {
            TakeHandshake()?.TrySetResult(serverVersion);
        }

        private void FailHandshake(Exception error)
        {
            TakeHandshake()?.TrySetException(error);
        }

        /// <summary>
        /// 取走等待中的握手并删掉它的超时计时器；没有等待中的握手时返回 null。
        /// </summary>
        private System.Threading.Tasks.TaskCompletionSource<uint> TakeHandshake()
        {
            var completion = _handshake;
            _handshake = null;

            if (_handshakeTimerId != 0)
            {
                Client.TimerScheduler?.Remove(_handshakeTimerId);
                _handshakeTimerId = 0;
            }

            return completion;
        }

        #endregion

        #region Disconnect

        private void RaiseDisconnected()
        {
            var handlers = Disconnected;

            if (handlers == null)
            {
                return;
            }

            Disconnected = null;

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

        #endregion
    
        internal void OnReceive(NetworkPackStream receivePackStream)
        {
            if (IsDisposed)
            {
                receivePackStream.Return();
                return;
            }
        
            _lastReceiveTime = Helper.TimeHelper.TickCount64;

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
        /// 监听服务器在这个 Session 上推送的消息，不用写 Message&lt;T&gt; 子类；和 Message&lt;T&gt; 处理器可以同时存在。只能在主线程调用。
        /// 消息在回调返回后会被回收，不要在回调之外持有它。Session 释放时监听自动清空，重连得到的新 Session 需要重新注册。
        /// </summary>
        public void On<T>(Action<Session, T> handler) where T : IMessage, new()
        {
            Client.CheckMainThread();
            MessageListener?.Add(handler);
        }

        /// <summary>
        /// 取消 <see cref="On{T}"/> 注册的监听。只能在主线程调用。
        /// </summary>
        public void Off<T>(Action<Session, T> handler) where T : IMessage, new()
        {
            Client.CheckMainThread();
            MessageListener?.Remove(handler);
        }

        /// <summary>
        /// 发送一个消息。只能在主线程调用。
        /// </summary>
        /// <param name="message">消息的实例</param>
        /// <param name="rpcId">如果是RPC消息需要传递一个RPCId</param>
        /// <typeparam name="T"></typeparam>
        public void Send<T>(T message, uint rpcId = 0) where T : IMessage
        {
            Client.CheckMainThread();

            if (IsDisposed)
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

        /// <summary>
        /// 发送一个 RPC 请求并等待回应。只能在主线程调用；回应和错误也都在主线程上返回。
        /// </summary>
        public FTask<IResponse> Call<T>(T request) where T : IRequest
        {
            Client.CheckMainThread();
            var task = FTask<IResponse>.Create();

            if (IsDisposed)
            {
                if (request.AutoReturn)
                {
                    request.Dispose();
                }

                task.SetException(new ObjectDisposedException(nameof(Session)));
                return task;
            }

            var rpcId = ++_rpcId;
            Callback.Add(rpcId, task);
            RaiseMessageSending(request);

            try
            {
                _network.Send(rpcId, request);
            }
            catch (Exception error)
            {
                Callback.Remove(rpcId);
                task.SetException(error);
                Log.Error(error);
            }

            return task;
        }
    }
}
