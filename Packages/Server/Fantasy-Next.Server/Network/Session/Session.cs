using Fantasy.Entitas;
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
    
    internal RoamingContext RoamingContext;
    
    public Scene Scene { get; private set; }
    public UInt128 PeerId { get; private set; }
    public uint RpcId { get; private set; }
    public bool IsDisposed { get; private set; }
    public long LastReceiveTime { get; private set; }
    public IPEndPoint RemoteEndPoint { get; private set; }
    
    ComponentRoot IComponentHost.GetComponentRoot(bool create) => ComponentRoot.Get(ref _componentRoot, this, Scene, create);

    internal Session(INetworkChannel channel, INetworkMessageScheduler messageScheduler, NetworkTarget networkTarget)
    {
        Scene = channel.Scene;
        PeerId = Scene.PeerIdFactory.Create();
        _channel = channel;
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