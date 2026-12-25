// ReSharper disable CheckNamespace
using System.Net;
using Fantasy.Network.Message;
using Fantasy.Stream;
using Fantasy.Tasks;

namespace Fantasy.Network;

internal interface INetwork : IDisposable
{
    Scene Scene { get; }
    bool IsDisposed { get; }
    NetworkTarget NetworkTarget { get; }
    SynchronizationContext Context { get; }
}

internal interface IServerNetwork : INetwork
{
    INetworkMessageScheduler MessageScheduler { get; }
    void Listen(string address);
    void RemoveChannel(uint channelId);
}

internal interface INetworkChannel : INetwork
{
    uint ChannelId { get; }
    IServerNetwork Network { get; }
    EndPoint RemoteEndPoint { get; }
    /// <summary>
    /// 最后一次从这个连接读到数据的时间；连接已经释放时为 0。
    /// </summary>
    long LastReceiveTime { get; }
    /// <summary>调用时接管一个引用。发送完成、丢弃或同步抛错时由通道负责归还一次。</summary>
    void Send(NetworkPackStream packStream);
}

/// <summary>
/// PeerSession 底下的传输：跨进程是 TCP 连接，同进程是直投到目标 Scene 线程。
/// </summary>
internal interface IPeerNetwork : IDisposable
{
    void Send(NetworkPackStream packStream);
}





