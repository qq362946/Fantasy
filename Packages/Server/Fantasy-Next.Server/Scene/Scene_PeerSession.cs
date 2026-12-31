using Fantasy.Discovery;
using Fantasy.IdFactory;
using Fantasy.Network;

namespace Fantasy;

public sealed partial class Scene
{
    // 已经处理到的目录版本。
    private long _directoryVersion = long.MaxValue;
    
    // 64 位进程中，每个引用占 8 字节
    // 65536 × 8 = 524288 字节 = 512 KiB
    // 加上数组头，本机实测为 524312 字节。
    // 1 个 Scene：约 65536 × 8 = 524288 字节 = 512 KiB
    // 10 个 Scene：约 5 MiB。
    // 100 个 Scene：约 50 MiB。
    // 1000 个 Scene：约 500 MiB
    // 一台服务器有1000个 Scene 的几率都非常低，所以拿这个来换取运行时的效率的方式非常值得。
    private readonly PeerSession[] _peerSessions = new PeerSession [ushort.MaxValue + 1];
    
    /// <summary>
    /// 创建目标 peerId 所属 Scene 的 Session。
    /// </summary>
    /// <param name="peerId">目标实体的 peerId。</param>
    /// <returns></returns>
    internal PeerSession GetPeerSession(ref UInt128 peerId)
    {
        var sceneId = PeerIdStruct.GetSceneId(ref peerId);

        var peerSession = _peerSessions[sceneId];
        if (peerSession is not null)
        {
            return peerSession;
        }

        // 目标 Scene 就在本进程（包括发给自己）：不走网络，直接投递到它的线程上。
        // Scene 的 PeerId 是 (ProcessId, SceneId)，查得到就说明它在本进程里；Context 在 Scene 释放的最后才置空。
        if (Process.TryGetScene(new PeerIdStruct(Process.Id, sceneId), out var target) && target.Context is { } targetContext)
        {
            peerSession = new PeerSession(this, sceneId);
            peerSession.ConnectLocal(target, targetContext);
            _peerSessions[sceneId] = peerSession;
            return peerSession;
        }
        
        var innerAddress = SceneDirectory.Get(sceneId).InnerAddress;

        if (SceneDirectory.IsUnreachable(sceneId))
        {
            // 刚连接失败过：不再去连，也不再记日志。和连接失败一样投递出去再释放，
            // 这期间登记的调用、转发和漫游路由都随之失败，走的是同一条路径。
            peerSession = new PeerSession(this, sceneId);
            _peerSessions[sceneId] = peerSession;
            Context.Post(peerSession.Dispose);
            return peerSession;
        }

        peerSession = new PeerSession(this, sceneId);
        peerSession.Connect(innerAddress);
        _peerSessions[sceneId] = peerSession;
        return peerSession;
    }

    /// <summary>
    /// 群发用：目标 Scene 已经不在目录里（下线后被服务发现删掉）时返回 false，调用方跳过它，继续发给其他目标。
    /// </summary>
    internal bool TryGetPeerSession(ref UInt128 peerId, out PeerSession peerSession)
    {
        try
        {
            peerSession = GetPeerSession(ref peerId);
            return true;
        }
        catch (KeyNotFoundException)
        {
            peerSession = null;
            return false;
        }
    }

    /// <summary>
    /// 本进程其他 Scene（或自己）直投过来的入站通道，相当于内网监听接受的连接。只在本 Scene 线程上访问。
    /// </summary>
    private HashSet<LocalPeerChannel> _localChannels;
    private bool _localChannelsClosed;

    /// <summary>
    /// 登记一个入站的同进程通道。已经开始释放、关闭了入站连接时返回 false。
    /// </summary>
    internal bool AddLocalChannel(LocalPeerChannel channel)
    {
        if (_localChannelsClosed || IsDisposed)
        {
            return false;
        }

        (_localChannels ??= new HashSet<LocalPeerChannel>()).Add(channel);
        return true;
    }

    internal void RemoveLocalChannel(LocalPeerChannel channel)
    {
        _localChannels?.Remove(channel);
    }

    /// <summary>
    /// 关闭所有入站的同进程通道，和关闭内网监听同时进行：对端的在途调用随之失败，之后再来的直投也会被拒绝。
    /// </summary>
    private void CloseLocalChannels()
    {
        _localChannelsClosed = true;

        if (_localChannels == null || _localChannels.Count == 0)
        {
            return;
        }

        // Dispose 会把通道从集合里移除，所以先复制一份。
        foreach (var channel in _localChannels.ToArray())
        {
            channel.Dispose();
        }

        _localChannels.Clear();
    }

    /// <summary>
    /// 移除一个缓存过的PeerSession，一般用不上，除非用服务发现等可以动态删减的情况。
    /// </summary>
    /// <param name="sceneId"></param>
    internal void RemovePeerSession(uint sceneId)
    {
        _peerSessions[sceneId] = null;
    }

    /// <summary>
    /// Scene 目录变化后，由 SceneDirectory 投递到当前 Scene 的线程上执行。replay 为 true 时是 Scene 启动时补发的全量。
    /// </summary>
    internal void OnSceneDirectoryChanged(long version, List<SceneEndpoint> removed, List<SceneEndpoint> added, bool replay)
    {
        if (IsDisposed)
        {
            return;
        }

        if (replay)
        {
            _directoryVersion = version;
        }
        else if (version <= _directoryVersion)
        {
            return;
        }

        if (removed != null)
        {
            foreach (var endpoint in removed)
            {
                // 连着的是已经下线的实例：断开，进行中的调用随之失败，下次发消息时按新地址重新连接。
                _peerSessions[endpoint.SceneId]?.Dispose();
            }
        }

        DiscoveryScheduler.Apply(removed, added, replay);
    }
}