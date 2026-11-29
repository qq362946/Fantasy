using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Fantasy.Exceptions;
using Fantasy.Network.Message;
using Fantasy.Stream;
using KCP;
// ReSharper disable InconsistentNaming
// ReSharper disable CheckNamespace

namespace Fantasy.Network.KCP;

/// <summary>
/// KCP 服务器网络通道。所有方法都在 Scene 线程上执行。
/// </summary>
internal sealed class KCPServerNetworkChannel : INetworkChannel
{
    private const byte KcpHeaderReceiveData = (byte)KcpHeader.ReceiveData;

    private readonly int _maxSndWnd;
    private Session _session;
    private IMessageParser _parser;
    private KCPServerNetwork _kcpServerNetwork;

    // 以下两个字段是 KCPServerNetwork 的更新调度状态，只由它读写。
    /// <summary>
    /// 在时间轮里的计划更新时间，0 表示不在时间轮里。
    /// </summary>
    internal long UpdateTime;
    /// <summary>
    /// 是否已经在本次 tick 的更新列表里。
    /// </summary>
    internal bool InUpdateList;

    public Kcp Kcp { get; private set; }
    public Scene Scene { get; private set; }
    public bool IsDisposed { get; private set; }
    public uint ChannelId { get; private set; }
    public NetworkTarget NetworkTarget { get; private set; }
    public IServerNetwork Network => _kcpServerNetwork;
    public EndPoint RemoteEndPoint { get; private set; }
    /// <summary>
    /// 远端地址，收包校验和发包使用，避免热路径上分配。
    /// </summary>
    public SocketAddress RemoteAddress { get; private set; }
    public long LastReceiveTime => _session?.LastReceiveTime ?? 0;
    public SynchronizationContext Context { get; private set; }

    public KCPServerNetworkChannel(Scene scene, SynchronizationContext context, uint channelId, SocketAddress remoteAddress, IPEndPoint remoteEndPoint, KCPServerNetwork network)
    {
        Scene = scene;
        Context = context;
        ChannelId = channelId;
        NetworkTarget = NetworkTarget.Outer;
        RemoteAddress = remoteAddress;
        RemoteEndPoint = remoteEndPoint;
        _kcpServerNetwork = network;
        _maxSndWnd = network.Settings.MaxSendWindowSize;

        // KCP 收到的总是一条完整消息，TCP 的解析器把它当成刚好一个包的流来解析即可。
        _parser = new OuterPacketParser(scene);

        Kcp = KCPFactory.Create(network.Settings, channelId, KcpSpanCallback);
        _session = new Session(this, network.MessageScheduler, NetworkTarget.Outer);
    }

    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;

        try
        {
            // 从网络移除并通知客户端断开。
            _kcpServerNetwork.RemoveChannel(ChannelId);
            _parser?.Dispose();
            _parser = null;
            Kcp?.Dispose();
            Kcp = null;
        }
        catch (Exception e)
        {
            Log.Error(e);
        }
        finally
        {
            ChannelId = 0;
            Scene = null;
            Context = null;
            RemoteEndPoint = null;
            RemoteAddress = null;
            _kcpServerNetwork = null;
            _session.Dispose();
            _session = null;
        }
    }

    #region Receive

    public void Input(ReadOnlyMemory<byte> buffer)
    {
        if (Kcp.Input(buffer.Span) < 0)
        {
            Dispose();
            return;
        }

        _session.MarkReceived();
        _kcpServerNetwork.AddUpdateChannel(this);

        while (!IsDisposed)
        {
            var peekSize = Kcp.PeekSize();

            if (peekSize < 0)
            {
                return;
            }

            // 使用减法，避免 MaxMessageSize + OuterPacketHeadLength 整数溢出。
            if (peekSize < Packet.OuterPacketHeadLength ||
                peekSize - Packet.OuterPacketHeadLength > Config.Network.MaxMessageSize)
            {
                Dispose();
                return;
            }

            var receiveBuffer = ArrayPool<byte>.Shared.Rent(peekSize);
            NetworkPackStream packStream = null;

            try
            {
                var receiveCount = Kcp.Receive(receiveBuffer.AsSpan(0, peekSize));
                Memory<byte> packet = receiveBuffer.AsMemory(0, receiveCount);

                // 一条 KCP 消息必须恰好是一个完整的包。
                if (receiveCount != peekSize || !_parser.Parse(ref packet, out packStream) || packet.Length != 0)
                {
                    packStream?.Return();
                    Dispose();
                    return;
                }
            }
            catch (PacketParserException e)
            {
                Log.Warning($"RemoteAddress:{RemoteEndPoint} \n{e}");
                Dispose();
                return;
            }
            catch (Exception e)
            {
                Log.Error(e);
                Dispose();
                return;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(receiveBuffer);
            }

            // 解析器已把包体复制进 packStream，接收数组可以先归还；业务处理里可能释放通道，所以放在 try 外面。
            _session.OnReceive(packStream);
        }
    }

    #endregion

    #region Send

    public void Send(NetworkPackStream packStream)
    {
        if (IsDisposed)
        {
            packStream.Return();
            return;
        }

        if (Kcp.WaitSendCount > _maxSndWnd)
        {
            // 检查等待发送的消息，如果超出两倍窗口大小，KCP作者给的建议是要断开连接
            Log.Warning($"ERR_KcpWaitSendSizeTooLarge {Kcp.WaitSendCount} > {_maxSndWnd}");
            packStream.Return();
            Dispose();
            return;
        }

        var packetLength = (int)packStream.Position;
        int sendCount;

        try
        {
            var maxPacketLength = (long)Kcp.MaximumSegmentSize * ushort.MaxValue;

            if (packetLength > maxPacketLength)
            {
                Log.Error($"KCP packet length {packetLength} exceeds the maximum {maxPacketLength} bytes. RemoteAddress:{RemoteEndPoint}");
                Dispose();
                return;
            }

            sendCount = Kcp.Send(packStream.GetBuffer().AsSpan(0, packetLength));
        }
        finally
        {
            packStream.Return();
        }

        if (sendCount != packetLength)
        {
            Log.Error($"ERR_KcpSendFailed {sendCount} != {packetLength} RemoteAddress:{RemoteEndPoint}");
            Dispose();
            return;
        }

        _kcpServerNetwork.AddUpdateChannel(this);
    }

    public void Send<T>(T message, UInt128 peerId, uint rpcId) where T : IMessage
    {
        Send(message, typeof(T), peerId, rpcId);
    }

    public void Send(IMessage message, Type messageType, UInt128 peerId, uint rpcId = 0)
    {
        if (IsDisposed)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }
            return;
        }

        Send(_parser.Pack(ref rpcId, ref peerId, messageType, message));
    }

    /// <summary>
    /// KCP 输出回调。buffer 前 5 个字节是预留给 KcpHeader 和 ChannelId 的。
    /// </summary>
    private void KcpSpanCallback(byte[] buffer, int count)
    {
        if (IsDisposed || count == 0)
        {
            return;
        }

        var channelId = ChannelId;
        buffer[0] = KcpHeaderReceiveData;
        MemoryMarshal.Write(buffer.AsSpan(1), in channelId);
        _kcpServerNetwork.SendTo(buffer.AsSpan(0, count + KCPFactory.FANTASY_KCP_RESERVED_HEAD), RemoteAddress);
    }

    #endregion
}
