using Fantasy.Entitas;
using Fantasy.Collections;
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

    private readonly NetworkTarget _networkTarget;
    private INetworkChannel _channel;
    private INetworkMessageScheduler _messageScheduler;
    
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
        var packStream = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
        packStream.Write(HandshakeResponsePacket, 0, HandshakeResponsePacket.Length);
        _channel.Send(packStream);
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
    /// 在所属 Scene 线程向同一 Scene 的外网会话广播。按会话去重，跳过已断开的连接。
    /// 单个连接同步发送抛错时记录异常并继续。返回成功提交的连接数，不等待回执。
    /// AutoReturn 消息在整个调用结束时归还一次。
    /// </summary>
    public static int Broadcast(IEnumerable<Session> sessions, IMessage message)
        => Broadcast(sessions, message, null);

    /// <summary>
    /// 单个连接同步发送抛错时，在当前线程调用 onError 并继续广播。传 null 时由框架记录。
    /// 失败的连接不重试、不计入返回值。参数校验、枚举和编码异常仍向调用方抛出。
    /// </summary>
    public static int Broadcast(IEnumerable<Session> sessions, IMessage message, Action<Session, Exception> onError)
    {
        var packet = new BroadcastPacket(message, ProtocolScope.Outer);
        try
        {
            if (sessions is not IReadOnlyList<Session> { Count: 1 } list)
            {
                return BroadcastMany(sessions, ref packet, onError);
            }

            var target = list[0];
            if (target is not { IsDisposed: false })
            {
                return 0;
            }
            target.CheckBroadcastTarget(target.Scene, nameof(sessions));
            return target.TrySendBroadcast(packet.EncodeSingle(target.Scene), onError) ? 1 : 0;
        }
        finally
        {
            packet.Dispose();
        }
    }

    private static int BroadcastMany(IEnumerable<Session> sessions, ref BroadcastPacket packet,
        Action<Session, Exception> onError)
    {
        using var lease = HashSetPool<Session>.Rent(out var seen);
        Scene scene = null;
        var submitted = 0;
        foreach (var session in sessions)
        {
            if (session is not { IsDisposed: false } || !seen.Add(session))
            {
                continue;
            }

            scene ??= session.Scene;
            session.CheckBroadcastTarget(scene, nameof(sessions));
            if (session.TrySendBroadcast(packet.GetPacket(scene).Retain(), onError))
            {
                submitted++;
            }
        }
        return submitted;
    }

    private bool TrySendBroadcast(NetworkPackStream packet, Action<Session, Exception> onError)
    {
        // 同步发送失败时通道可能已经关闭并清空了 PeerId。
        var peerId = PeerId;
        try
        {
            // 通道已接管这个引用，即使抛错也不能在这里重复归还。
            Send(packet);
            return true;
        }
        catch (Exception error)
        {
            if (onError == null)
            {
                Log.Error($"Session.Broadcast failed. PeerId:{peerId} {error}");
            }
            else
            {
                try
                {
                    onError(this, error);
                }
                catch (Exception callbackError)
                {
                    Log.Error($"Session.Broadcast onError failed. PeerId:{peerId} Send:{error} Callback:{callbackError}");
                }
            }
            return false;
        }
    }

    private void CheckBroadcastTarget(Scene scene, string paramName)
    {
        if (Scene != scene || _networkTarget != NetworkTarget.Outer)
        {
            throw new ArgumentException("Broadcast requires outer sessions on the same Scene.", paramName);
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
        Send((IMessage)message, typeof(T), peerId, rpcId);
    }

    /// <summary>
    /// 发送一个已经打好的包；将一个引用交给通道，发送完成或丢弃时归还。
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
        Send((IMessage)message, messageType, peerId, rpcId);
    }

    internal void Send(IMessage message, Type messageType, UInt128 peerId, uint rpcId)
    {
        if (IsDisposed || _channel.IsDisposed)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }

        Send(Packet.Pack(Scene, _networkTarget, messageType, message, rpcId, peerId));
    }
}
