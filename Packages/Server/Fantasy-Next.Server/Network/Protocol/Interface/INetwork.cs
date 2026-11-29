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
    void Send(NetworkPackStream packStream);
    void Send<T>(T message, UInt128 peerId, uint rpcId) where T : IMessage;
    void Send(IMessage message, Type messageType, UInt128 peerId, uint rpcId = 0);
}

/// <summary>
/// PeerSession 底下的传输：跨进程是 TCP 连接，同进程是直投到目标 Scene 线程。
/// </summary>
internal interface IPeerNetwork : IDisposable
{
    void Send(NetworkPackStream packStream);
    void Send<T>(T message, UInt128 peerId, uint rpcId) where T : IPeerMessage;
    void Send(IMessage message, Type messageType, UInt128 peerId, uint rpcId);
}





