using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Fantasy.Helper;
using Fantasy.Network.Message;
using Fantasy.Stream;
using Fantasy.Tasks;
using KCP;
// ReSharper disable InconsistentNaming
// ReSharper disable CheckNamespace

namespace Fantasy.Network.KCP
{
    /// <summary>
    /// KCP 客户端网络。握手、收发和 KCP 更新都在主线程上执行，接收是每帧轮询一次非阻塞 Socket。
    /// 协议和参数必须与服务器的 KCPServerNetwork 保持一致（KcpHeader、KCPSettings、Base 下的 KCP 源码都是从服务器复制的）。
    /// </summary>
    internal sealed class KCPClientNetwork : INetwork
    {
        private readonly Session session;
        private readonly SynchronizationContext context;
        private readonly int _maxReceivePerFrame;

        public KCPClientNetwork(Session session, SynchronizationContext context, int maxReceivePerFrame)
        {
            this.session = session;
            this.context = context;
            // 小于等于 0 表示不限制。
            _maxReceivePerFrame = maxReceivePerFrame <= 0 ? int.MaxValue : maxReceivePerFrame;
        }

        // 握手包可能丢失，连接成功之前每隔这么久重发一次请求。
        private const int ConnectRetryInterval = 500;
        private const int ReceiveBufferSize = ushort.MaxValue;

        private Kcp _kcp;
        private Socket _socket;
        private uint _channelId;
        private int _maxSndWnd;
        private bool _isInit;
        private bool _isConnected;
        private bool _isRemoteDisconnect;

        private long _connectTimeoutId;
        private long _connectRetryId;
        private long _updateTimerId;

        private KCPSettings _settings;
        private OuterPacketParser _parser;

        // Connect 的等待方；连接成功、失败或释放时完成一次。
        private FTask<bool> _connectTask;
        private Exception _connectError;

        private Action _kcpUpdate;
        private Action _receive;

        private readonly byte[] _sendBuff = new byte[5];
        private readonly byte[] _receiveBuffer = new byte[ReceiveBufferSize];
        private readonly long _startTime = TimeHelper.TickCount64;

        private bool IsDisposed { get; set; }
        private long TimeNow => TimeHelper.TickCount64 - _startTime;

        #region Connect

        public async FTask<bool> Connect(string remoteAddress, int connectTimeout)
        {
            if (_isInit)
            {
                throw new NotSupportedException("KCPClientNetwork Has already been Connected. If you want to call Connect again, please re instantiate it.");
            }

            _isInit = true;

            var remoteEndPoint = IPEndPointHelper.Parse(remoteAddress, false);
            var connectTask = FTask<bool>.Create();
            _connectTask = connectTask;

            // 之后的所有状态都只在主线程上读写。
            context.Post(() => StartConnect(remoteEndPoint, remoteAddress, connectTimeout));

            if (await connectTask)
            {
                return true;
            }

            throw _connectError ?? new ObjectDisposedException(nameof(KCPClientNetwork));
        }

        private void StartConnect(IPEndPoint remoteEndPoint, string remoteAddress, int connectTimeout)
        {
            if (IsDisposed)
            {
                return;
            }

            try
            {
                _socket = new Socket(remoteEndPoint.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
                _socket.SetSocketBufferToOsLimit();
                _socket.SetSioUdpConnReset();
                // UDP 的 Connect 只是记下对端地址，不发包、立即返回。之后可以直接用 Send / Receive，并且系统只把来自服务器的包交给这个 Socket。
                _socket.Connect(remoteEndPoint);
                _socket.Blocking = false;

                _settings = KCPSettings.Create();
                _maxSndWnd = _settings.MaxSendWindowSize;
                _channelId = CreateChannelId();
                _kcp = KCPFactory.Create(_settings, _channelId, KcpOutput);
                _parser = new OuterPacketParser(session);

                _kcpUpdate = KcpUpdate;
                _receive = Receive;

                _connectTimeoutId = Client.TimerScheduler.OnceTimer(connectTimeout, () =>
                {
                    _connectTimeoutId = 0;
                    _connectError ??= new TimeoutException($"连接超时：{remoteAddress}，等待 {connectTimeout}ms");
                    Dispose(SessionDisconnectReason.NetworkError);
                });
                _connectRetryId = Client.TimerScheduler.RepeatedTimer(ConnectRetryInterval, SendRequestConnection);

                SendRequestConnection();
                Receive();
            }
            catch (Exception e)
            {
                _connectError ??= e;
                Dispose(SessionDisconnectReason.NetworkError);
            }
        }

        private void OnConnected()
        {
            RemoveTimer(ref _connectTimeoutId);
            RemoveTimer(ref _connectRetryId);
            _isConnected = true;

            // 启动 KCP 更新：每次更新后按 Kcp.Check 的结果安排下一次，之后一直有一个计时器在排队。
            KcpUpdate();

            var connectTask = _connectTask;
            _connectTask = null;
            connectTask?.SetResult(true);
        }

        #endregion

        public void Dispose()
        {
            Dispose(SessionDisconnectReason.Local);
        }

        private void Dispose(SessionDisconnectReason reason)
        {
            if (IsDisposed)
            {
                return;
            }

            IsDisposed = true;

            try
            {
                RemoveTimer(ref _connectTimeoutId);
                RemoveTimer(ref _connectRetryId);
                RemoveTimer(ref _updateTimerId);

                if (_socket != null)
                {
                    // 服务器已经通知断开时不用再回发。
                    if (!_isRemoteDisconnect)
                    {
                        SendHeader(KcpHeader.Disconnect);
                    }

                    _socket.Dispose();
                    _socket = null;
                }

                _kcp?.Dispose();
                _kcp = null;
                _parser?.Dispose();
            }
            catch (Exception e)
            {
                Log.Error(e);
            }
            finally
            {
                var connectTask = _connectTask;
                _connectTask = null;

                try
                {
                    // 还在连接中：让 Connect 的等待方以失败结束。
                    connectTask?.SetResult(false);
                }
                finally
                {
                    session.Dispose(reason);
                }
            }
        }

        #region Receive

        /// <summary>
        /// 每帧执行一次：收取已经到达的包，然后把自己投递到下一帧。
        /// </summary>
        private void Receive()
        {
            // 单帧最多收 _maxReceivePerFrame 个包，剩下的留在 Socket 缓冲区里下一帧再收，避免积压时一帧处理太久。
            for (var i = 0; i < _maxReceivePerFrame; i++)
            {
                if (IsDisposed)
                {
                    return;
                }

                var count = _socket.Receive(_receiveBuffer, 0, _receiveBuffer.Length, SocketFlags.None, out var error);

                if (error == SocketError.WouldBlock || error == SocketError.IOPending)
                {
                    break;
                }

                OnReceive(error, count);
            }

            if (!IsDisposed)
            {
                // SynchronizationContext.Update 只执行本帧开始时已在队列里的回调，所以这次投递在下一帧执行。
                context.Post(_receive);
            }
        }

        private void OnReceive(SocketError socketError, int receivedBytes)
        {
            if (socketError != SocketError.Success)
            {
                // 已 Connect 的 UDP Socket 会收到 ICMP 错误（比如服务器端口没有监听时的 ConnectionRefused）：服务器不可达。
                if (!_isConnected)
                {
                    _connectError ??= new SocketException((int)socketError);
                }

                Dispose(SessionDisconnectReason.NetworkError);
                return;
            }

            if (receivedBytes < 5)
            {
                return;
            }

            try
            {
                var header = (KcpHeader)_receiveBuffer[0];
                var channelId = BinaryPrimitives.ReadUInt32LittleEndian(_receiveBuffer.AsSpan(1, 4));
                ReceiveData(header, channelId, _receiveBuffer.AsMemory(5, receivedBytes - 5));
            }
            catch (Exception e)
            {
                Log.Error(e);
                Dispose(SessionDisconnectReason.ProtocolError);
            }
        }

        private void ReceiveData(KcpHeader header, uint channelId, ReadOnlyMemory<byte> buffer)
        {
            if (channelId != _channelId)
            {
                return;
            }

            switch (header)
            {
                case KcpHeader.ReceiveData:
                {
                    if (buffer.Length == 0)
                    {
                        break;
                    }

                    // 服务器发出的 KCP 数据不会超过 mtu。
                    if (buffer.Length > _settings.Mtu)
                    {
                        Dispose(SessionDisconnectReason.ProtocolError);
                        break;
                    }

                    Input(buffer);
                    break;
                }
                // ChannelId 在服务器上已被别的客户端占用，换一个重新请求。
                case KcpHeader.RepeatChannelId:
                {
                    if (_isConnected)
                    {
                        break;
                    }

                    var channelIdNew = CreateChannelId();
                    var kcpNew = KCPFactory.Create(_settings, channelIdNew, KcpOutput);
                    _kcp.Dispose();
                    _kcp = kcpNew;
                    _channelId = channelIdNew;
                    SendRequestConnection();
                    break;
                }
                // 服务器收到了连接请求，等待客户端确认。
                case KcpHeader.WaitConfirmConnection:
                {
                    if (!_isConnected)
                    {
                        SendHeader(KcpHeader.ConfirmConnection);
                    }

                    break;
                }
                // 服务器已经创建连接，握手完成。
                case KcpHeader.ConfirmConnection:
                {
                    if (!_isConnected)
                    {
                        OnConnected();
                    }

                    break;
                }
                case KcpHeader.Disconnect:
                {
                    _isRemoteDisconnect = true;
                    Dispose(SessionDisconnectReason.RemoteClosed);
                    break;
                }
            }
        }

        private void Input(ReadOnlyMemory<byte> buffer)
        {
            if (_kcp.Input(buffer.Span) < 0)
            {
                Dispose(SessionDisconnectReason.ProtocolError);
                return;
            }

            while (!IsDisposed)
            {
                var peekSize = _kcp.PeekSize();

                if (peekSize < 0)
                {
                    return;
                }

                // 使用减法，避免 MaxMessageSize + PacketHeadLength 整数溢出。
                if (peekSize < Packet.PacketHeadLength ||
                    peekSize - Packet.PacketHeadLength > Client.MaxMessageSize)
                {
                    Dispose(SessionDisconnectReason.ProtocolError);
                    return;
                }

                var receiveBuffer = ArrayPool<byte>.Shared.Rent(peekSize);
                NetworkPackStream packStream = null;

                try
                {
                    var receiveCount = _kcp.Receive(receiveBuffer.AsSpan(0, peekSize));
                    Memory<byte> packet = receiveBuffer.AsMemory(0, receiveCount);

                    // 一条 KCP 消息必须恰好是一个完整的包。
                    if (receiveCount != peekSize || !_parser.Parse(ref packet, out packStream) || packet.Length != 0)
                    {
                        packStream?.Return();
                        Dispose(SessionDisconnectReason.ProtocolError);
                        return;
                    }
                }
                catch (Exception e)
                {
                    Log.Warning($"{e}");
                    Dispose(SessionDisconnectReason.ProtocolError);
                    return;
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(receiveBuffer);
                }

                // 解析器已把包体复制进 packStream，接收数组可以先归还；业务处理里可能释放连接，所以放在 try 外面。
                session.OnReceive(packStream);
            }
        }

        #endregion

        #region Update

        private void KcpUpdate()
        {
            _updateTimerId = 0;

            if (IsDisposed)
            {
                return;
            }

            var kcpNow = unchecked((uint)TimeNow);

            try
            {
                _kcp.Update(kcpNow);
            }
            catch (Exception e)
            {
                Log.Error(e);
            }

            // 同一个分片重传达到 dead_link 次后 KCP 把 State 置为 -1：服务器已经不可达。
            if (_kcp.State == uint.MaxValue)
            {
                Dispose(SessionDisconnectReason.NetworkError);
                return;
            }

            // Kcp.Check 返回的时间不会晚于下一次 flush，所以收发数据时不需要另外触发更新。
            var delay = unchecked((int)(_kcp.Check(kcpNow) - kcpNow));
            _updateTimerId = Client.TimerScheduler.OnceTimer(Math.Max(delay, 1), _kcpUpdate);
        }

        #endregion

        #region Send

        public void Send(NetworkPackStream packStream)
        {
            // Session 在连接成功后才交给使用者，正常不会在连接完成前发送。
            if (IsDisposed || !_isConnected)
            {
                packStream.Return();
                return;
            }

            SendPackStream(packStream);
        }

        public void Send<T>(uint rpcId, T message) where T : IMessage
        {
            if (IsDisposed || !_isConnected)
            {
                if (message.AutoReturn)
                {
                    message.Dispose();
                }
                return;
            }

            SendPackStream(_parser.Pack(ref rpcId, typeof(T), message));
        }

        private void SendPackStream(NetworkPackStream packStream)
        {
            if (_kcp.WaitSendCount > _maxSndWnd)
            {
                // 检查等待发送的消息，如果超出两倍窗口大小，KCP作者给的建议是要断开连接
                Log.Warning($"ERR_KcpWaitSendSizeTooLarge {_kcp.WaitSendCount} > {_maxSndWnd}");
                packStream.Return();
                Dispose(SessionDisconnectReason.NetworkError);
                return;
            }

            var packetLength = (int)packStream.Position;
            int sendCount;

            try
            {
                var maxPacketLength = (long)_kcp.MaximumSegmentSize * ushort.MaxValue;

                if (packetLength > maxPacketLength)
                {
                    throw new InvalidOperationException($"KCP packet length {packetLength} exceeds the maximum {maxPacketLength} bytes.");
                }

                sendCount = _kcp.Send(packStream.GetBuffer().AsSpan(0, packetLength));
            }
            finally
            {
                packStream.Return();
            }

            if (sendCount != packetLength)
            {
                Log.Error($"ERR_KcpSendFailed {sendCount} != {packetLength}");
                Dispose(SessionDisconnectReason.NetworkError);
            }
        }

        /// <summary>
        /// KCP 输出回调。buffer 前 5 个字节是预留给 KcpHeader 和 ChannelId 的。
        /// </summary>
        private void KcpOutput(byte[] buffer, int count)
        {
            if (IsDisposed || count == 0)
            {
                return;
            }

            buffer[0] = (byte)KcpHeader.ReceiveData;
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(1, 4), _channelId);
            SocketSend(buffer.AsSpan(0, count + KCPFactory.FANTASY_KCP_RESERVED_HEAD));
        }

        private void SendRequestConnection()
        {
            SendHeader(KcpHeader.RequestConnection);
        }

        private void SendHeader(KcpHeader header)
        {
            _sendBuff[0] = (byte)header;
            BinaryPrimitives.WriteUInt32LittleEndian(_sendBuff.AsSpan(1, 4), _channelId);
            SocketSend(_sendBuff);
        }

        private void SocketSend(ReadOnlySpan<byte> buffer)
        {
            try
            {
                _socket?.Send(buffer, SocketFlags.None);
            }
            catch (SocketException ex) when (
                ex.SocketErrorCode == SocketError.WouldBlock ||
                ex.SocketErrorCode == SocketError.IOPending ||
                ex.SocketErrorCode == SocketError.NoBufferSpaceAvailable ||
                ex.SocketErrorCode == SocketError.Interrupted ||
                ex.SocketErrorCode == SocketError.OperationAborted ||
                // 服务器不可达时发送也会报这两个错误，统一由接收一侧处理断开。
                ex.SocketErrorCode == SocketError.ConnectionRefused ||
                ex.SocketErrorCode == SocketError.ConnectionReset)
            {
            }
            catch (SocketException ex)
            {
                Log.Error($"KCP Send SocketException:{ex.SocketErrorCode} {ex.Message}");
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        #endregion

        private void RemoveTimer(ref long timerId)
        {
            if (timerId == 0)
            {
                return;
            }

            Client.TimerScheduler?.Remove(timerId);
            timerId = 0;
        }

        private static uint CreateChannelId()
        {
            Span<byte> bytes = stackalloc byte[4];
            RandomNumberGenerator.Fill(bytes);
            var value = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            return 0xC0000000u | (value & 0x7FFFFFFFu);
        }
    }
}
