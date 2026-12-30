using Fantasy.Collections;
using Fantasy.Collections.Pooled;
using Fantasy.Entitas;
using System.Buffers.Binary;
using System.Net;
using Fantasy.Helper;
using Fantasy.Network.Message;
using Fantasy.Roaming;
using Fantasy.Stream;

namespace Fantasy.Network;

public sealed class Session : IComponentHost
{
    private ComponentRoot _componentRoot;

    private INetworkChannel _channel;
    private INetworkMessageScheduler _messageScheduler;
    private readonly NetworkTarget _networkTarget;
    
    internal RoamingContext RoamingContext;
    
    public Scene Scene { get; private set; }
    public UInt128 PeerId { get; private set; }
    public uint RpcId { get; private set; }
    public bool IsDisposed { get; private set; }
    public long LastReceiveTime { get; private set; }
    public IPEndPoint RemoteEndPoint { get; private set; }
    
    ComponentRoot IComponentHost.GetComponentRoot(bool create) => ComponentRoot.Get(ref _componentRoot, this, Scene, create);

    /// <summary>
    /// 客户端是否已经完成协议版本握手。只有外网 Session 使用：握手完成之前不处理任何其他消息。
    /// </summary>
    internal bool IsHandshaked;

    // 握手响应只有包头：服务器的协议版本放在 RpcId 的位置上。只构造一次，所有 Session 共用。
    private static readonly byte[] HandshakeResponsePacket = CreateHandshakeResponsePacket();

    private static byte[] CreateHandshakeResponsePacket()
    {
        var packet = new byte[Packet.OuterPacketHeadLength];
        BinaryPrimitives.WriteInt32LittleEndian(packet, -1);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(Packet.PacketLength), FrameworkOpCode.HandshakeResponse);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(Packet.RpcIdLocation), Packet.ProtocolVersion);
        return packet;
    }

    /// <summary>
    /// 把服务器的协议版本告诉客户端。
    /// </summary>
    internal void SendHandshakeResponse()
    {
        if (IsDisposed)
        {
            return;
        }

        // 流发送完会被通道归还到池里，不能缓存流本身，所以缓存的是包的内容。
        _channel.Send(NetworkBufferPool.Rent(NetworkStreamSource.Pack, HandshakeResponsePacket));
    }

    internal Session(INetworkChannel channel, INetworkMessageScheduler messageScheduler, NetworkTarget networkTarget)
    {
        Scene = channel.Scene;
        PeerId = Scene.PeerIdFactory.Create();
        _channel = channel;
        _networkTarget = networkTarget;
        _messageScheduler = messageScheduler;
        LastReceiveTime = TimeHelper.Now;
        RemoteEndPoint = (IPEndPoint)channel.RemoteEndPoint;
    }

    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }
        
        IsDisposed = true;

        // 最先销毁挂在身上的组件：它们的 Destroy 系统里还能用 Scene 和这个 Session 的数据。
        _componentRoot?.Dispose();
        _componentRoot = null;

        RoamingContext?.OnSessionClosed();

        RpcId = 0;
        LastReceiveTime = 0;
        RemoteEndPoint = null;

        _channel.Dispose();
        _channel = null;
        _messageScheduler = null;
        Scene = null;
        PeerId = 0;
    }

    /// <summary>
    /// 记录"刚刚从网络读到了数据"的时间。通道每次从 Socket 读到一批数据时调用一次，
    /// </summary>
    internal void MarkReceived()
    {
        LastReceiveTime = TimeHelper.Now;
    }

    internal void OnReceive(NetworkPackStream receivePackStream)
    {
        if (IsDisposed)
        {
            receivePackStream.Return();
            return;
        }

        try
        {
            _messageScheduler.Scheduler(this, receivePackStream);
        }
        catch (Exception e)
        {
            // 如果解析失败，只有一种可能，那就是有人恶意发包。
            // 所以这里强制关闭了当前连接。不让对方一直发包。
            Log.Error(e);
            Dispose();
        }
    }

    /// <summary>
    /// 发送一个消息
    /// </summary>
    /// <param name="message">消息的实例</param>
    /// <param name="rpcId">如果是RPC消息需要传递一个RPCId</param>
    /// <typeparam name="T"></typeparam>
    public void Send<T>(T message, uint rpcId = 0) where T : IMessage
    {
        Send<T>(message, 0, rpcId);
    }

    /// <summary>
    /// 发送一个消息
    /// </summary>
    /// <param name="message">消息的实例</param>
    /// <param name="rpcId">如果是RPC消息需要传递一个RPCId</param>
    /// <param name="peerId">peerId</param>
    /// <typeparam name="T"></typeparam>
    public void Send<T>(T message, UInt128 peerId, uint rpcId = 0) where T : IMessage
    {
        if (IsDisposed)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }

        _channel.Send(message, peerId, rpcId);
    }
    
    /// <summary>
    /// 把同一条消息发给多个外网 Session：只序列化一次，所有连接共用同一个已编码的包。
    /// 在这些 Session 所属的 Scene 线程调用。已断开的 Session 被跳过，重复的 Session 会收到多次。
    /// 消息按 AutoReturn 归还一次，调用之后不要再读写它。
    /// </summary>
    public static void Broadcast<T>(IEnumerable<Session> sessions, T message) where T : IMessage
    {
        using var lease = ListPool<Session>.Rent(out var targets);

        foreach (var session in sessions)
        {
            if (session is not { IsDisposed: false })
            {
                continue;
            }

            if (session._networkTarget != NetworkTarget.Outer)
            {
                throw new ArgumentException("Session.Broadcast only supports outer sessions.", nameof(sessions));
            }

            targets.Add(session);
        }

        if (targets.Count == 0)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }
        
        var packStream = OuterPacketParser.Pack(targets[0].Scene, 0, typeof(T), message);
        Broadcast(targets, packStream);
    }

    /// <summary>
    /// 把一个已经打好的外网包交给多个 Session 共用：每个连接持有一个引用，各自发完归还一次。
    /// </summary>
    internal static void Broadcast(PooledList<Session> targets, NetworkPackStream packStream)
    {
        packStream.Retain(targets.Count - 1);

        foreach (var session in targets)
        {
            try
            {
                session.Send(packStream);
            }
            catch
            {
                // 广播时某个连接发不出去是正常情况，不记日志，也不能影响其他连接。它那一份引用不在这里归还：
            }
        }
    }

    /// <summary>
    /// 发送一个已经打好的包；流的所有权交给通道。
    /// </summary>
    internal void Send(NetworkPackStream packStream)
    {
        if (IsDisposed)
        {
            packStream.Return();
            return;
        }

        _channel.Send(packStream);
    }

    public void Send(IPeerMessage message, Type messageType, UInt128 peerId, uint rpcId = 0)
    {
        if (IsDisposed)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }

        _channel.Send(message, messageType, peerId, rpcId);
    }
}