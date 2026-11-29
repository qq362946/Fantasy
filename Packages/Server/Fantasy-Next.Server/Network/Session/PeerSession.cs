using Fantasy.Discovery;
using Fantasy.Stream;

namespace Fantasy.Network;

internal sealed class PeerSession
{
    private readonly Scene _scene;
    
    private readonly uint _targetSceneId;
    private IPeerNetwork _network;
    private readonly PeerSessionMessageScheduler _messageScheduler;
    private string _remoteAddress;
    
    public bool IsDisposed { get; private set; }

    private bool CannotSend => IsDisposed || _network == null;

    /// <summary>
    /// 创建后调用 <see cref="Connect"/> 或 <see cref="ConnectLocal"/> 之一。两个都不调用就是不去连接的会话：
    /// 目标刚连接失败过时使用，消息一律丢弃，由调用方投递释放。
    /// </summary>
    public PeerSession(Scene scene, uint targetSceneId)
    {
        _scene = scene;
        _targetSceneId = targetSceneId;
        _messageScheduler = new PeerSessionMessageScheduler(_scene.MessageDispatcher, _scene.PeerMessenger);
    }

    public void Connect(string remoteAddress)
    {
        _remoteAddress = remoteAddress;
        var network = new TCPClientNetwork(_scene, _scene.Context, this);
        _network = network;
        network.Connect(remoteAddress);
    }

    /// <summary>
    /// 目标 Scene 在同一个进程里：不走网络，打好的包直接投递到它的线程上。
    /// </summary>
    public void ConnectLocal(Scene target, SynchronizationContext targetContext)
    {
        _network = new LocalPeerNetwork(_scene, target, targetContext, this);
    }

    internal void OnConnected()
    {
        SceneDirectory.MarkReachable(_targetSceneId);
    }

    internal void OnConnectFailed()
    {
        SceneDirectory.MarkUnreachable(_targetSceneId, _remoteAddress);
    }

    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }
        
        IsDisposed = true;
        
        _network?.Dispose();
        _scene.RemovePeerSession(_targetSceneId);
        _scene.PeerMessenger?.OnPeerSessionClosed(_targetSceneId);
        _scene.RoamingScheduler?.OnPeerSessionClosed(_targetSceneId);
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
            _messageScheduler.Scheduler(receivePackStream);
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
    /// 发送一个已经打好的包；流的所有权交给网络层。
    /// </summary>
    public void Send(NetworkPackStream packStream)
    {
        if (CannotSend)
        {
            packStream.Return();
            return;
        }

        _network.Send(packStream);
    }

    public void Send<T>(T message, uint rpcId = 0) where T : IPeerMessage
    {
        if (CannotSend)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }
        
        _network.Send(message, 0, rpcId);
    }

    public void Send<T>(T message, UInt128 peerId, uint rpcId = 0) where T : IPeerMessage
    {
        if (CannotSend)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }

        _network.Send(message, peerId, rpcId);
    }

    public void Send(IMessage message, Type messageType, UInt128 peerId, uint rpcId = 0)
    {
        if (CannotSend)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }

        _network.Send(message, messageType, peerId, rpcId);
    }
}