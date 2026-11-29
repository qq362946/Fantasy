using Fantasy.Stream;
// ReSharper disable CheckNamespace
// ReSharper disable PossibleNullReferenceException

namespace Fantasy.Network;

/// <summary>
/// 同进程直投的源端：目标 Scene 和自己在同一个进程里时，PeerSession 用它代替 TCP 连接。
/// </summary>
/// <remarks>
/// 消息照常打包，Scene 之间仍然只交换字节、不共享消息对象（消息有池化，发送方可能马上回收它）。
/// 打好的包原地改成解析后的样子，直接投递到目标 Scene 的线程上，省掉的是 Socket 收发和拆包。
/// 本类的成员只在源 Scene 线程上访问；目标端是 <see cref="LocalPeerChannel"/>，两端只通过 Post 交互。
/// </remarks>
internal sealed class LocalPeerNetwork : IPeerNetwork
{
    private bool _isDisposed;
    private readonly PeerSession _session;
    private readonly InnerPacketParser _parser;
    private readonly LocalPeerChannel _channel;
    private readonly SynchronizationContext _targetContext;

    internal readonly SendOrPostCallback OnReceiveCallback;

    /// <summary>
    /// 目标端关闭了（目标 Scene 释放，或它那边的 Session 出错），投递到源线程上执行。
    /// </summary>
    internal static readonly SendOrPostCallback RemoteClosedCallback = state => ((LocalPeerNetwork)state).Dispose();

    public LocalPeerNetwork(Scene scene, Scene target, SynchronizationContext targetContext, PeerSession session)
    {
        _session = session;
        _parser = new InnerPacketParser(scene);
        _targetContext = targetContext;
        OnReceiveCallback = OnReceive;
        _channel = new LocalPeerChannel(target, targetContext, this, scene.Context);
        // 目标端的 Session 要用目标 Scene 的 PeerIdFactory，必须到目标线程上去建；之后投递的包都排在它后面。
        // 目标 Scene 恰好在这之前关闭了上下文时，这次投递会被丢弃，在途调用靠 RPC 超时（20 秒）结束；窗口极小，出问题再给上下文加"关闭后拒绝投递"。
        _targetContext.Post(LocalPeerChannel.OpenCallback, _channel);
    }

    public void Send(NetworkPackStream packStream)
    {
        if (_isDisposed)
        {
            packStream.Return();
            return;
        }

        Deliver(packStream);
    }

    public void Send<T>(T message, UInt128 peerId, uint rpcId) where T : IPeerMessage
    {
        if (_isDisposed)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }

        Deliver(_parser.Pack(ref rpcId, ref peerId, typeof(T), message));
    }

    public void Send(IMessage message, Type messageType, UInt128 peerId, uint rpcId)
    {
        if (_isDisposed)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }

        Deliver(_parser.Pack(ref rpcId, ref peerId, messageType, message));
    }

    private void Deliver(NetworkPackStream packStream)
    {
        packStream.ToUnpacked();
        _targetContext.Post(_channel.OnDeliverCallback, packStream);
    }

    private void OnReceive(object state)
    {
        var packStream = (NetworkPackStream)state;

        if (_isDisposed)
        {
            packStream.Return();
            return;
        }

        _session.OnReceive(packStream);
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _parser.Dispose();
        _targetContext.Post(LocalPeerChannel.CloseCallback, _channel);
        _session.Dispose();
    }
}
