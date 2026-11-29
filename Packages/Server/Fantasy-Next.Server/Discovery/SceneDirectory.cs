using System.Collections.Concurrent;

namespace Fantasy.Discovery;

/// <summary>
/// 当前能找到的全部 Scene。只用配置表时内容就是配置表；打开服务发现时内容来自服务发现，会在运行中变化。
/// 可以在任意线程查询。
/// </summary>
public static class SceneDirectory
{
    private static readonly Lock Lock = new();

    // 整张表替换，发布之后不再修改，所以查询不用加锁。
    private static volatile Dictionary<uint, SceneEndpoint> _scenes = new();

    // 本进程注册的 Scene。服务发现推来的数据可能比本地注册晚（比如一次阻塞查询在注册前就取好了全量），
    // 不能让它把本地 Scene 删掉或改掉，所以每次变化后都把这些覆盖回去。只在 Lock 里读写。
    private static readonly Dictionary<uint, SceneEndpoint> Pinned = new();

    // 每次变化加一，随通知一起投递。Scene 启动时补发的全量带着当时的版本，更早的通知已经包含在里面，Scene 会跳过它们。只在 Lock 里读写。
    private static long _version;

    internal static readonly ISceneDirectorySink Sink = new DirectorySink();

    // 连接失败后多久内算作不可达。服务发现要等记录过期才会删除挂掉的 Scene（Consul 约 2 × ttl），这段时间里不必每条消息都去连一次。
    private const int UnreachableMilliseconds = 5000;

    // 连接失败的 Scene：连不上的那个实例（地址和 Epoch）和到期时间。目录里换了实例（地址或 Epoch 变了，包括在原地址重启）就不再算。各个 Scene 线程都会读写。
    private static readonly ConcurrentDictionary<uint, (string Address, long Epoch, long Until)> Unreachable = new();

    public static bool TryGet(uint sceneId, out SceneEndpoint endpoint)
    {
        return _scenes.TryGetValue(sceneId, out endpoint);
    }

    public static SceneEndpoint Get(uint sceneId)
    {
        if (_scenes.TryGetValue(sceneId, out var endpoint))
        {
            return endpoint;
        }

        throw new KeyNotFoundException($"Scene {sceneId} is not in the scene directory: it is not configured, not discovered yet, or has gone offline.");
    }

    public static IReadOnlyCollection<SceneEndpoint> GetAll()
    {
        return _scenes.Values;
    }

    /// <summary>
    /// 按类型查找，跳过刚连接失败、暂时不可达的 Scene（见 IsUnreachable），用来挑选发消息的目标。
    /// </summary>
    public static IReadOnlyList<SceneEndpoint> GetBySceneType(string sceneType)
    {
        return _scenes.Values.Where(endpoint => endpoint.SceneType == sceneType && !IsUnreachable(endpoint.SceneId)).ToList();
    }

    /// <summary>
    /// 按世界和类型查找，跳过暂时不可达的 Scene（见 IsUnreachable）。
    /// </summary>
    public static IReadOnlyList<SceneEndpoint> GetBySceneType(uint worldId, string sceneType)
    {
        return _scenes.Values.Where(endpoint => endpoint.WorldId == worldId && endpoint.SceneType == sceneType && !IsUnreachable(endpoint.SceneId)).ToList();
    }

    /// <summary>
    /// 这个 Scene 是否刚连接失败过（5 秒内）。这期间发给它的消息不再去连接，直接按连接失败处理：调用抛出 PeerDisconnectedException。
    /// 通常是它已经挂掉、服务发现还没把它删除；5 秒后会再试一次连接，连上了就恢复。它重启（Epoch 变了）或换了地址时立刻恢复。
    /// </summary>
    public static bool IsUnreachable(uint sceneId)
    {
        return Unreachable.TryGetValue(sceneId, out var mark) && Environment.TickCount64 < mark.Until &&
               _scenes.TryGetValue(sceneId, out var endpoint) && endpoint.InnerAddress == mark.Address && endpoint.Epoch == mark.Epoch;
    }

    internal static void MarkUnreachable(uint sceneId, string address)
    {
        // 连接期间目录已经换了实例时，这次失败说的是旧实例，不标记新的。
        if (_scenes.TryGetValue(sceneId, out var endpoint) && endpoint.InnerAddress == address)
        {
            Unreachable[sceneId] = (address, endpoint.Epoch, Environment.TickCount64 + UnreachableMilliseconds);
        }
    }

    internal static void MarkReachable(uint sceneId)
    {
        Unreachable.TryRemove(sceneId, out _);
    }

    // Host 关闭时调用，这时 Scene 都已经关闭，不需要通知。
    internal static void Clear()
    {
        lock (Lock)
        {
            Pinned.Clear();
            Unreachable.Clear();
            _scenes = new Dictionary<uint, SceneEndpoint>();
        }
    }

    /// <summary>
    /// 本地 Scene 开始监听后，在 Scene.CreateAsync 的最后调用。
    /// local 不为空（打开了服务发现）时先把它固定进目录：同进程的其他 Scene 马上就能找到它，不等注册，也不会被服务发现推来的旧数据覆盖。
    /// 然后把目录里已有的全部 Scene 补发给这个 Scene（SceneDiscoveryLifecycle.OnSceneAdded）。
    /// </summary>
    internal static void OnSceneStarted(Scene scene, SceneEndpoint local)
    {
        lock (Lock)
        {
            if (local != null)
            {
                Validate(local);
                Pinned[local.SceneId] = local;
                Apply(_ => { });
            }

            var version = _version;
            var current = _scenes.Values.ToList();
            scene.Context.Post(() => scene.OnSceneDirectoryChanged(version, null, current, replay: true));
        }
    }

    /// <summary>
    /// 本进程的 Scene 注销后调用。记录留在目录里，等服务发现报告它下线时再删除。
    /// </summary>
    internal static void Unpin(uint sceneId)
    {
        lock (Lock)
        {
            Pinned.Remove(sceneId);
        }
    }

    private static void Apply(Action<Dictionary<uint, SceneEndpoint>> change)
    {
        lock (Lock)
        {
            var old = _scenes;
            var next = new Dictionary<uint, SceneEndpoint>(old);
            change(next);

            foreach (var (sceneId, endpoint) in Pinned)
            {
                next[sceneId] = endpoint;
            }

            _scenes = next;
            // 在锁里投递，保证每个 Scene 收到通知的顺序和目录变化的顺序一致。
            Notify(old, next);
        }
    }

    private static void Notify(Dictionary<uint, SceneEndpoint> old, Dictionary<uint, SceneEndpoint> next)
    {
        List<SceneEndpoint> removed = null;
        List<SceneEndpoint> added = null;

        foreach (var (sceneId, endpoint) in old)
        {
            if (!next.TryGetValue(sceneId, out var current))
            {
                (removed ??= new List<SceneEndpoint>()).Add(endpoint);
            }
            else if (current.InnerAddress != endpoint.InnerAddress || current.Epoch != endpoint.Epoch)
            {
                // 换了实例：对本地 Scene 来说就是旧的下线、新的上线。
                (removed ??= new List<SceneEndpoint>()).Add(endpoint);
                (added ??= new List<SceneEndpoint>()).Add(current);
            }
        }

        foreach (var (sceneId, endpoint) in next)
        {
            if (!old.ContainsKey(sceneId))
            {
                (added ??= new List<SceneEndpoint>()).Add(endpoint);
            }
        }

        if (removed != null || added != null)
        {
            var version = ++_version;
            Scene_ThreadScheduler.Post(scene => scene.OnSceneDirectoryChanged(version, removed, added, replay: false));
        }
    }

    // 数据来自注册中心，进目录之前检查一遍。
    private static void Validate(SceneEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        if (endpoint.SceneId is 0 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(endpoint), endpoint.SceneId, "SceneId must be between 1 and 65535.");
        }

        if (string.IsNullOrEmpty(endpoint.InnerAddress))
        {
            throw new ArgumentException($"Scene {endpoint.SceneId} has no InnerAddress.", nameof(endpoint));
        }
    }

    private sealed class DirectorySink : ISceneDirectorySink
    {
        public void Reset(IEnumerable<SceneEndpoint> endpoints)
        {
            ArgumentNullException.ThrowIfNull(endpoints);
            var list = endpoints.ToList();

            foreach (var endpoint in list)
            {
                Validate(endpoint);
            }

            Apply(scenes =>
            {
                scenes.Clear();

                foreach (var endpoint in list)
                {
                    scenes[endpoint.SceneId] = endpoint;
                }
            });
        }

        public void Upsert(SceneEndpoint endpoint)
        {
            Validate(endpoint);
            Apply(scenes => scenes[endpoint.SceneId] = endpoint);
        }

        public void Remove(uint sceneId)
        {
            Apply(scenes => scenes.Remove(sceneId));
        }

        public void Lost(SceneEndpoint endpoint, string reason)
        {
            ArgumentNullException.ThrowIfNull(endpoint);
            var message = $"Scene {endpoint.SceneId} was taken by another instance in the service registry ({reason}); this process stops so that only one instance serves it.";
            Log.Error(message);
            Host.Fail(new InvalidOperationException(message));
        }
    }
}
