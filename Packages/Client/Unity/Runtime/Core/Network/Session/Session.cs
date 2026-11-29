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
        /// ProtoBuf序列化器
        /// </summary>
        public ProtoBufSerialize ProtoBufSerialize { get; private set; }
    
        /// <summary>
        /// 消息分发器
        /// </summary>
        public MessageDispatcher MessageDispatcher { get; private set; }
    
        /// <summary>
        /// 消息调度器
        /// </summary>
        private ClientMessageScheduler MessageScheduler { get; set; }
    
        public bool IsDisposed => Id == 0;

        private SessionDisconnectReason _disconnectReason;
        
        /// <summary>
        /// Session 断开后触发一次，此时 Session 已经释放（IsDisposed 为 true）。
        /// </summary>
        public event Action<Session, SessionDisconnectReason> Disconnected;
        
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
            _network.Send(packStream);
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
                MessageScheduler.Scheduler(receivePackStream);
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
