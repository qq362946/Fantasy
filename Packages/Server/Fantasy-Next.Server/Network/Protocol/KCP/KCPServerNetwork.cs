using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Fantasy.Collections.List;
using Fantasy.Helper;
using Fantasy.Network.Message;
// ReSharper disable InconsistentNaming
// ReSharper disable CheckNamespace

namespace Fantasy.Network.KCP;

internal readonly struct PendingConnection(uint channelId, SocketAddress remoteAddress, long time)
{
    public readonly uint ChannelId = channelId;
    public readonly long TimeOutId = time + 10 * 1000; // 设置10秒超时，如果10秒内没有确认连接则删除。
    public readonly SocketAddress RemoteAddress = remoteAddress;
}

/// <summary>
/// KCP 服务器网络。UDP Socket 为非阻塞模式，所有收发和 KCP 更新都由 Scene 线程上的 1 毫秒重复计时器驱动。
/// </summary>
internal sealed class KCPServerNetwork : IServerNetwork
{
    private Socket _socket;
    private long _startTime;
    private long _pendingMinTime = long.MaxValue;

    private long _updateTimerId;
    private long _idleTimerId;

    // 收发都用 SocketAddress 重载，避免每个包分配 IPEndPoint / 序列化地址。
    private IPEndPoint _anyEndPoint;
    private SocketAddress _receiveAddress;
    private ValueTask<int> _pendingReceive;
    private bool _hasPendingReceive;
    private const int MinReceiveCountPerUpdate = 2048;
    private const int MaxReceiveCountPerUpdate = 32768;
    private const int ReceiveCountPerConnection = 12;

    private const int ReceiveBufferSize = ushort.MaxValue;
    private readonly byte[] _sendBuff = new byte[5];
    private readonly byte[] _receiveBuffer = new byte[ReceiveBufferSize];

    // 更新时间轮：每格一毫秒。Kcp.Check 返回的延迟不超过 interval，所以长度只需大于 interval；超出的会被提前到最后一格，提前 Update 是无害的。
    private const int UpdateWheelSize = 64;
    private const int UpdateWheelMask = UpdateWheelSize - 1;
    private long _updateWheelTime;
    // 时间轮和更新列表都直接存通道对象，排程状态（UpdateTime / InUpdateList）记在通道上。
    // 时间轮里记录的时间与通道的 UpdateTime 不一致的条目视为已作废（惰性删除，避免 O(N) 的 Remove）。
    private readonly List<(KCPServerNetworkChannel Channel, long Time)>[] _updateWheel = CreateUpdateWheel();

    private readonly List<long> _pendingTimeOutTime = new List<long>();
    // 本次 tick 要执行 Kcp.Update 的通道；靠通道的 InUpdateList 去重。
    private readonly List<KCPServerNetworkChannel> _updateChannels = new List<KCPServerNetworkChannel>();

    private readonly Dictionary<uint, PendingConnection> _pendingConnection = new Dictionary<uint, PendingConnection>();
    private readonly SortedOneToManyList<long, uint> _pendingConnectionTimeOut = new SortedOneToManyList<long, uint>();
    private readonly Dictionary<uint, KCPServerNetworkChannel> _connectionChannel = new Dictionary<uint, KCPServerNetworkChannel>();
    private readonly List<KCPServerNetworkChannel> _idleChannels = new List<KCPServerNetworkChannel>();
    private readonly List<KCPServerNetworkChannel> _deadChannels = new List<KCPServerNetworkChannel>();

    public Scene Scene { get; private set; }
    public bool IsDisposed { get; private set; }
    public NetworkTarget NetworkTarget { get; private set; }
    public INetworkMessageScheduler MessageScheduler { get; private set; }
    public SynchronizationContext Context { get; private set; }
    public KCPSettings Settings { get; private set; }

    private long TimeNow => Environment.TickCount64 - _startTime;

    // KCP 只用于客户端和服务器之间的外网连接，不支持服务器之间的内网连接。
    internal KCPServerNetwork(Scene scene, SynchronizationContext context)
    {
        Scene = scene;
        Context = context;
        NetworkTarget = NetworkTarget.Outer;
        Settings = KCPSettings.Create();
        MessageScheduler = new OuterMessageScheduler(Scene.MessageDispatcher);
    }

    public void Listen(string address)
    {
        var socketBindAddress = IPEndPointHelper.Parse(address, true);

        _startTime = Environment.TickCount64;
        _socket = new Socket(socketBindAddress.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        _socket.Blocking = false;
        _socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, false);

        if (socketBindAddress.AddressFamily == AddressFamily.InterNetworkV6)
        {
            _socket.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.IPv6Only, false);
        }

        _socket.Bind(socketBindAddress);
        _socket.SetSocketBufferToOsLimit();
        _socket.SetSioUdpConnReset();

        _anyEndPoint = socketBindAddress.AddressFamily == AddressFamily.InterNetworkV6
            ? new IPEndPoint(IPAddress.IPv6Any, 0)
            : new IPEndPoint(IPAddress.Any, 0);

        _receiveAddress = new SocketAddress(socketBindAddress.AddressFamily);

        // 计时器只能在 Scene 线程上操作，所以投递过去再创建；放在 Listen 末尾，保证计时器跑起来时 Socket 已经就绪。
        Context.Post(StartTimer);
    }

    private void StartTimer()
    {
        if (IsDisposed)
        {
            return;
        }

        _updateTimerId = Scene.TimerScheduler.RepeatedTimer(1, Update);

        // UDP 没有断线通知，客户端直接消失时主要靠空闲检测回收。
        // 任意一项小于等于 0 表示不检测。
        if (Config.Session.IdleTimeout > 0 && Config.Session.IdleInterval > 0)
        {
            _idleTimerId = Scene.TimerScheduler.RepeatedTimer(Config.Session.IdleInterval, CheckIdle);
        }
    }

    /// <summary>
    /// 断开超过 IdleTimeout 没有收到任何数据（包括心跳）的连接。
    /// </summary>
    private void CheckIdle()
    {
        var deadline = TimeHelper.Now - Config.Session.IdleTimeout;

        foreach (var channel in _connectionChannel.Values)
        {
            if (channel.LastReceiveTime < deadline)
            {
                _idleChannels.Add(channel);
            }
        }

        // Dispose 会把通道从 _connectionChannel 里移除，所以不能在上面的遍历里直接调用。
        foreach (var channel in _idleChannels)
        {
            channel.Dispose();
        }

        _idleChannels.Clear();
    }

    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;

        if (_updateTimerId != 0)
        {
            Scene.TimerScheduler.Remove(ref _updateTimerId);
        }

        if (_idleTimerId != 0)
        {
            Scene.TimerScheduler.Remove(ref _idleTimerId);
        }

        // Socket 还开着时释放通道，RemoveChannel 会给每个客户端发断开包。
        foreach (var channel in _connectionChannel.Values.ToArray())
        {
            channel.Dispose();
        }

        _connectionChannel.Clear();
        _pendingConnection.Clear();
        _updateChannels.Clear();
        _pendingTimeOutTime.Clear();
        _pendingConnectionTimeOut.Clear();

        foreach (var bucket in _updateWheel)
        {
            bucket.Clear();
        }

        if (_socket != null)
        {
            _socket.Dispose();
            _socket = null;
        }

        // 挂起的接收会随 Socket 关闭以 OperationAborted 结束，不需要再取结果。
        _pendingReceive = default;
        _hasPendingReceive = false;

        Scene = null;
        Context = null;
        MessageScheduler = null;
        NetworkTarget = NetworkTarget.None;
    }

    #region ReceiveSocket

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int GetReceiveCountPerUpdate()
    {
        return Math.Clamp(_connectionChannel.Count * ReceiveCountPerConnection, MinReceiveCountPerUpdate, MaxReceiveCountPerUpdate);
    }

    private void ReceiveSocket()
    {
        var maxReceiveCount = GetReceiveCountPerUpdate();

        for (var i = 0; i < maxReceiveCount; i++)
        {
            if (IsDisposed || _socket == null)
            {
                return;
            }

            try
            {
                ValueTask<int> receive;

                if (_hasPendingReceive)
                {
                    // 上一个 tick 没数据时挂起的接收：还没完成就等下一个 tick，这里不做任何系统调用。
                    if (!_pendingReceive.IsCompleted)
                    {
                        return;
                    }

                    receive = _pendingReceive;
                    _pendingReceive = default;
                    _hasPendingReceive = false;
                }
                else
                {
                    // 上一次接收会把 Size 改成实际地址长度，这里恢复成缓冲区全长。
                    _receiveAddress.Size = _receiveAddress.Buffer.Length;

                    // Socket 里有数据时同步完成，只有一次系统调用。
                    receive = _socket.ReceiveFromAsync(_receiveBuffer.AsMemory(), SocketFlags.None, _receiveAddress);

                    if (!receive.IsCompleted)
                    {
                        // 没数据：不注册回调，下一个 tick 再来看结果，所有处理仍然只在 Scene 线程。
                        // 挂起期间 _receiveBuffer 和 _receiveAddress 归这次接收所有，不能再发起第二次接收。
                        _pendingReceive = receive;
                        _hasPendingReceive = true;
                        return;
                    }
                }

                // 接收失败时在这里抛出 SocketException。
                var receivedBytes = receive.GetAwaiter().GetResult();

                if (receivedBytes < 5)
                {
                    continue;
                }

                var memory = _receiveBuffer.AsMemory(0, receivedBytes);
                var span = memory.Span;

                var header = (KcpHeader)span[0];
                var channelId = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(1, 4));
                var payload = memory.Slice(5);

                ReceiveData(header, channelId, payload, _receiveAddress);
            }
            catch (SocketException ex) when (
                ex.SocketErrorCode == SocketError.WouldBlock ||
                ex.SocketErrorCode == SocketError.IOPending ||
                ex.SocketErrorCode == SocketError.NoBufferSpaceAvailable ||
                ex.SocketErrorCode == SocketError.OperationAborted)
            {
                return;
            }
            catch (SocketException ex) when (
                ex.SocketErrorCode == SocketError.ConnectionReset ||
                ex.SocketErrorCode == SocketError.NetworkReset)
            {
                // Windows 会把之前发出的包引来的 ICMP 错误（端口不可达、TTL 超时）报在接收上：
                // 那只说明某一个包没送到，监听本身没有问题，继续收下一个包。
                continue;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException ex)
            {
                Log.Error($"KCP ReceiveFrom SocketException:{ex.SocketErrorCode} {ex.Message}");
                Dispose();
                return;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return;
            }
        }
    }

    #endregion

    #region ReceiveData

    /// <param name="buffer"></param>
    /// <param name="address">接收用的共享地址对象，下一次接收会被覆盖；需要保存时必须 CloneAddress。</param>
    /// <param name="header"></param>
    /// <param name="channelId"></param>
    private void ReceiveData(KcpHeader header, uint channelId, ReadOnlyMemory<byte> buffer, SocketAddress address)
    {
        // 已建立连接的数据包和断开包必须来自握手时记录的终端。
        if (header is KcpHeader.ReceiveData or KcpHeader.Disconnect)
        {
            if (!_connectionChannel.TryGetValue(channelId, out var channel) ||
                !channel.RemoteAddress.Equals(address))
            {
                // 不记录日志，避免伪造数据包造成日志放大。
                return;
            }

            if (header == KcpHeader.Disconnect)
            {
                RemoveChannel(channelId);
                return;
            }

            if (buffer.Length == 0)
            {
                return;
            }

            // 限制进入 KCP 的 UDP 数据长度，防止超大恶意分片占用非托管内存
            if (buffer.Length > Settings.Mtu)
            {
                RemoveChannel(channelId);
                return;
            }

            channel.Input(buffer);
            return;
        }

        switch (header)
        {
            // 客户端请求建立KCP连接
            case KcpHeader.RequestConnection:
            {
                if (_pendingConnection.TryGetValue(channelId, out var pendingConnection))
                {
                    if (address.Equals(pendingConnection.RemoteAddress))
                    {
                        // 同一客户端重复请求，重新发送待确认握手。
                        SendHeader(KcpHeader.WaitConfirmConnection, channelId, address);
                    }
                    else
                    {
                        // 不同客户端使用了相同的通道ID。
                        SendHeader(KcpHeader.RepeatChannelId, channelId, address);
                    }

                    break;
                }

                if (_connectionChannel.TryGetValue(channelId, out var requestChannel))
                {
                    // 连接已经建立：同一客户端重新发送最终确认，否则通知通道ID重复。
                    SendHeader(requestChannel.RemoteAddress.Equals(address)
                        ? KcpHeader.ConfirmConnection
                        : KcpHeader.RepeatChannelId, channelId, address);
                    break;
                }

                AddPendingConnection(channelId, CloneAddress(address));
                break;
            }
            // 客户端确认建立KCP连接
            case KcpHeader.ConfirmConnection:
            {
                if (_connectionChannel.TryGetValue(channelId, out var confirmChannel))
                {
                    if (confirmChannel.RemoteAddress.Equals(address))
                    {
                        // 最终确认可能丢失，收到重复确认时再次发送。
                        SendHeader(KcpHeader.ConfirmConnection, channelId, address);
                    }

                    break;
                }

                if (!ConfirmPendingConnection(channelId, address, out var remoteAddress))
                {
                    break;
                }

                if (AddConnection(channelId, remoteAddress))
                {
                    SendHeader(KcpHeader.ConfirmConnection, channelId, remoteAddress);
                }

                break;
            }
        }
    }

    #endregion

    #region Update

    private void Update()
    {
        ReceiveSocket();

        if (IsDisposed)
        {
            return;
        }

        var timeNow = TimeNow;
        CheckUpdateTimerOut(timeNow);
        UpdateChannel(timeNow);
        PendingTimerOut(timeNow);
    }

    private static List<(KCPServerNetworkChannel Channel, long Time)>[] CreateUpdateWheel()
    {
        var wheel = new List<(KCPServerNetworkChannel Channel, long Time)>[UpdateWheelSize];

        for (var i = 0; i < wheel.Length; i++)
        {
            wheel[i] = new List<(KCPServerNetworkChannel Channel, long Time)>();
        }

        return wheel;
    }

    private void CheckUpdateTimerOut(long nowTime)
    {
        if (nowTime <= _updateWheelTime)
        {
            return;
        }

        // 落后超过一圈时（比如 GC 停顿）转一整圈即可：轮里所有有效条目的时间都不晚于 nowTime。
        var endTime = Math.Min(nowTime, _updateWheelTime + UpdateWheelSize);

        for (var time = _updateWheelTime + 1; time <= endTime; time++)
        {
            var bucket = _updateWheel[(int)(time & UpdateWheelMask)];

            if (bucket.Count == 0)
            {
                continue;
            }

            foreach (var (channel, scheduledTime) in bucket)
            {
                // 通道已被重新排程时，这条记录已作废。已释放的通道由 UpdateChannel 跳过。
                if (channel.UpdateTime == scheduledTime)
                {
                    channel.UpdateTime = 0;
                    channel.InUpdateList = true;
                    _updateChannels.Add(channel);
                }
            }

            bucket.Clear();
        }

        _updateWheelTime = nowTime;
    }

    private void UpdateChannel(long timeNow)
    {
        var kcpNow = unchecked((uint)timeNow);

        // 按下标遍历：Kcp.Update 的输出回调只发 UDP 包，不会释放通道；即使中途有通道被追加进来，也会在本次一并处理。
        for (var i = 0; i < _updateChannels.Count; i++)
        {
            var channel = _updateChannels[i];
            channel.InUpdateList = false;

            // 通道释放时不会从列表里移除，在这里跳过。
            if (channel.IsDisposed)
            {
                continue;
            }

            channel.Kcp.Update(kcpNow);

            // 同一个分片重传达到 dead_link 次后 KCP 把 State 置为 -1：对端已经不可达，不再排程，否则会一直重传下去。
            // 一般是空闲检测先断开；空闲检测关闭（IdleTimeout / IdleInterval <= 0）时靠这里回收。
            if (channel.Kcp.State == uint.MaxValue)
            {
                _deadChannels.Add(channel);
                continue;
            }

            var delay = unchecked((int)(channel.Kcp.Check(kcpNow) - kcpNow));
            AddUpdateChannel(channel, timeNow + delay);
        }

        _updateChannels.Clear();

        if (_deadChannels.Count == 0)
        {
            return;
        }

        // Dispose 会触发业务回调，业务里可能给别的通道发消息而修改 _updateChannels，所以放在遍历结束之后。
        foreach (var channel in _deadChannels)
        {
            Log.Warning($"KCP dead link, RemoteAddress:{channel.RemoteEndPoint} ChannelId:{channel.ChannelId}");
            channel.Dispose();
        }

        _deadChannels.Clear();
    }

    private void PendingTimerOut(long timeNow)
    {
        if (_pendingConnectionTimeOut.Count == 0 || _pendingMinTime > timeNow)
        {
            return;
        }

        _pendingTimeOutTime.Clear();
        _pendingMinTime = long.MaxValue;

        foreach (var kv in _pendingConnectionTimeOut)
        {
            var timeId = kv.Key;

            if (timeId > timeNow)
            {
                _pendingMinTime = timeId;
                break;
            }

            _pendingTimeOutTime.Add(timeId);
        }

        foreach (var timeId in _pendingTimeOutTime)
        {
            foreach (var channelId in _pendingConnectionTimeOut[timeId])
            {
                _pendingConnection.Remove(channelId);
            }

            _pendingConnectionTimeOut.RemoveKey(timeId);
        }
    }

    /// <summary>
    /// 让通道在下一次 Update 时立刻执行 Kcp.Update（收到数据或有新数据要发时调用）。
    /// </summary>
    internal void AddUpdateChannel(KCPServerNetworkChannel channel)
    {
        // 已经排在时间轮里的通道不用提前：排程时间来自 Kcp.Check，不会晚于下一次 flush（ts_flush），
        // 而 Kcp.Update 在 ts_flush 之前什么都不做，提前执行只是多跑一次 Update 和 Check。
        if (channel.UpdateTime != 0 || channel.InUpdateList)
        {
            return;
        }

        channel.InUpdateList = true;
        _updateChannels.Add(channel);
    }

    private void AddUpdateChannel(KCPServerNetworkChannel channel, long tillTime)
    {
        // 当前毫秒已经处理过，最早排到下一毫秒；最晚不能超过一圈，否则会和已处理的格子重叠。
        // 下限至少是 1，所以 UpdateTime 可以用 0 表示"不在时间轮里"。
        tillTime = Math.Clamp(tillTime, _updateWheelTime + 1, _updateWheelTime + UpdateWheelSize - 1);
        channel.UpdateTime = tillTime;
        _updateWheel[(int)(tillTime & UpdateWheelMask)].Add((channel, tillTime));
    }

    #endregion

    #region Pending

    private void AddPendingConnection(uint channelId, SocketAddress address)
    {
        var pendingConnection = new PendingConnection(channelId, address, TimeNow);

        if (pendingConnection.TimeOutId < _pendingMinTime)
        {
            _pendingMinTime = pendingConnection.TimeOutId;
        }

        _pendingConnection.Add(channelId, pendingConnection);
        _pendingConnectionTimeOut.Add(pendingConnection.TimeOutId, channelId);
        SendHeader(KcpHeader.WaitConfirmConnection, channelId, address);
    }

    /// <param name="remoteAddress">握手时保存的地址副本，可以直接交给通道持有。</param>
    private bool ConfirmPendingConnection(uint channelId, SocketAddress address, out SocketAddress remoteAddress)
    {
        if (!_pendingConnection.TryGetValue(channelId, out var pendingConnection) ||
            !address.Equals(pendingConnection.RemoteAddress))
        {
            remoteAddress = null;
            return false;
        }

        _pendingConnection.Remove(channelId);
        _pendingConnectionTimeOut.RemoveValue(pendingConnection.TimeOutId, pendingConnection.ChannelId);
        remoteAddress = pendingConnection.RemoteAddress;
        return true;
    }

    private static SocketAddress CloneAddress(SocketAddress address)
    {
        var clone = new SocketAddress(address.Family, address.Size);
        address.Buffer.Span.Slice(0, address.Size).CopyTo(clone.Buffer.Span);
        return clone;
    }

    #endregion

    #region Connection

    private bool AddConnection(uint channelId, SocketAddress address)
    {
        KCPServerNetworkChannel channel = null;

        try
        {
            // IPEndPoint 只在建立连接时创建一次，给 Session 等上层使用；收发热路径只用 SocketAddress。
            var remoteEndPoint = (IPEndPoint)_anyEndPoint.Create(address);
            channel = new KCPServerNetworkChannel(Scene, Context, channelId, address, remoteEndPoint, this);
            _connectionChannel.Add(channelId, channel);
            return true;
        }
        catch (Exception e)
        {
            // 单个连接初始化失败不能影响其他连接。
            Log.Error(e);
            channel?.Dispose();
            return false;
        }
    }

    public void RemoveChannel(uint channelId)
    {
        // 不用从更新列表和时间轮里移除：通道释放后 UpdateChannel 会跳过它，时间轮里的引用最多 64 毫秒后清掉。
        if (!_connectionChannel.Remove(channelId, out var channel))
        {
            return;
        }

        SendHeader(KcpHeader.Disconnect, channelId, channel.RemoteAddress);

        // 通道主动 Dispose 时会回调到这里，这时它已经是 IsDisposed，不会重复释放。
        if (!channel.IsDisposed)
        {
            channel.Dispose();
        }
    }

    #endregion

    #region Send

    private void SendHeader(KcpHeader header, uint channelId, SocketAddress address)
    {
        _sendBuff[0] = (byte)header;
        MemoryMarshal.Write(_sendBuff.AsSpan(1), in channelId);
        SendTo(_sendBuff.AsSpan(0, 5), address);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SendTo(ReadOnlySpan<byte> buffer, SocketAddress address)
    {
        try
        {
            _socket?.SendTo(buffer, SocketFlags.None, address);
        }
        catch (SocketException ex) when (
            ex.SocketErrorCode == SocketError.WouldBlock ||
            ex.SocketErrorCode == SocketError.IOPending ||
            ex.SocketErrorCode == SocketError.NoBufferSpaceAvailable ||
            ex.SocketErrorCode == SocketError.Interrupted ||
            ex.SocketErrorCode == SocketError.OperationAborted)
        {
        }
        catch (SocketException ex)
        {
            Log.Error($"KCP SendTo SocketException:{ex.SocketErrorCode} {ex.Message}");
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
}
