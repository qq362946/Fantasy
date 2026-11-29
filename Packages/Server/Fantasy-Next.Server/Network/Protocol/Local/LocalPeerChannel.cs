using System.Net;
using Fantasy.Stream;
// ReSharper disable PossibleNullReferenceException

namespace Fantasy.Network;

/// <summary>
/// 同进程直投的目标端：相当于目标 Scene 内网监听接受的那条连接，处理器通过它的 Session 回包。
/// 除构造外，本类的成员只在目标 Scene 线程上访问。
/// </summary>
internal sealed class LocalPeerChannel : INetworkChannel
{
    private Session _session;
    private InnerPacketParser _parser;
    private readonly LocalPeerNetwork _source;
    private readonly SynchronizationContext _sourceContext;

    public Scene Scene { get; }
    public bool IsDisposed { get; private set; }
    public NetworkTarget NetworkTarget => NetworkTarget.Inner;
    public SynchronizationContext Context { get; }
    public uint ChannelId => 0;
    public IServerNetwork Network => null;
    public EndPoint RemoteEndPoint => null;
    public long LastReceiveTime => _session?.LastReceiveTime ?? 0;

    internal readonly SendOrPostCallback OnDeliverCallback;
    internal static readonly SendOrPostCallback OpenCallback = state => ((LocalPeerChannel)state).Open();
    internal static readonly SendOrPostCallback CloseCallback = state => ((LocalPeerChannel)state).Dispose();

    public LocalPeerChannel(Scene target, SynchronizationContext targetContext, LocalPeerNetwork source, SynchronizationContext sourceContext)
    {
        Scene = target;
        Context = targetContext;
        _source = source;
        _sourceContext = sourceContext;
        OnDeliverCallback = OnDeliver;
    }

    private void Open()
    {
        // 源端在打开之前就关闭了。
        if (IsDisposed)
        {
            return;
        }

        // 目标 Scene 已经在释放、关闭了入站连接：和 TCP 连接被拒绝一样，让源端立刻失败。
        if (!Scene.AddLocalChannel(this))
        {
            Dispose();
            return;
        }

        _parser = new InnerPacketParser(Scene);
        _session = new Session(this, new InnerMessageScheduler(Scene, Scene.MessageDispatcher, Scene.PeerMessenger), NetworkTarget.Inner);
    }

    private void OnDeliver(object state)
    {
        var packStream = (NetworkPackStream)state;

        if (IsDisposed)
        {
            packStream.Return();
            return;
        }

        _session.OnReceive(packStream);
    }

    public void Send(NetworkPackStream packStream)
    {
        if (IsDisposed)
        {
            packStream.Return();
            return;
        }

        Reply(packStream);
    }

    public void Send<T>(T message, UInt128 peerId, uint rpcId) where T : IMessage
    {
        if (IsDisposed)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }

        Reply(_parser.Pack(ref rpcId, ref peerId, typeof(T), message));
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

        Reply(_parser.Pack(ref rpcId, ref peerId, messageType, message));
    }

    private void Reply(NetworkPackStream packStream)
    {
        packStream.ToUnpacked();
        _sourceContext.Post(_source.OnReceiveCallback, packStream);
    }

    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;
        Scene.RemoveLocalChannel(this);
        _parser?.Dispose();
        // Session.Dispose 会回调这里，IsDisposed 已经挡住了重入。
        _session?.Dispose();
        _session = null;
        // 和 TCP 断开一样通知源端：它那边等着的调用和漫游路由随之失败。
        _sourceContext.Post(LocalPeerNetwork.RemoteClosedCallback, _source);
    }
}