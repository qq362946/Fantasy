using Fantasy.Assembly;
using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

/// <summary>
/// 路由损坏的原因。
/// </summary>
public enum RoamingRouteBrokenReason
{
    /// <summary>
    /// 目标端自己关闭了 Terminus：业务层调用了 Close / Dispose，或者目标 Scene 正在关闭。
    /// </summary>
    TerminusClosed = 1,
    /// <summary>
    /// 到目标 Scene 的连接断开了。
    /// </summary>
    SceneDisconnected = 2,
    /// <summary>
    /// 传送在限定时间内既没有提交也没有取消。
    /// </summary>
    MigrateTimeout = 3,
    /// <summary>
    /// 传送期间排队的消息超过了上限。
    /// </summary>
    QueueOverflow = 4
}

/// <summary>
/// 管理当前 Scene 上的全部 <see cref="RoamingContext"/>，按 roamingId 索引。
/// </summary>
public sealed partial class RoamingScheduler(Scene scene) : IAssemblyLifecycle
{
    private sealed class NoLifecycle : RoamingLifecycle
    {
        public override int RoamingType => 0;
    }
    
    private bool _isClosed;

    private static readonly RoamingLifecycle Default = new NoLifecycle();
    
    private readonly Dictionary<int, RoamingLifecycle> _lifecycles = new();
    private readonly Dictionary<long, List<int>> _manifestRoamingTypes = new();
    private readonly Dictionary<long, RoamingContext> _contexts = new();

    /// <summary>
    /// 指定 roamingType 的路由通知回调；业务层没有提供时返回一个什么都不做的。
    /// </summary>
    internal RoamingLifecycle Lifecycle(int roamingType)
    {
        return _lifecycles.GetValueOrDefault(roamingType, Default);
    }

    #region AssemblyManifest

    internal async FTask<RoamingScheduler> Initialize()
    {
        await AssemblyLifecycle.Add(this);
        return this;
    }

    public Task OnLoad(AssemblyManifest assemblyManifest)
    {
        return AssemblyLifecycle.RunOnContext(scene.Context, () =>
        {
            // 重载时先摘掉这个程序集上一次注册的。
            Unload(assemblyManifest.AssemblyManifestId);
            var roamingTypes = new List<int>();
            _manifestRoamingTypes[assemblyManifest.AssemblyManifestId] = roamingTypes;

            foreach (var lifecycle in assemblyManifest.CreateCollected<RoamingLifecycle>(scene.SceneType))
            {
                Register(lifecycle);
                roamingTypes.Add(lifecycle.RoamingType);
            }
        });
    }

    public Task OnUnload(AssemblyManifest assemblyManifest)
    {
        return AssemblyLifecycle.RunOnContext(scene.Context, () => Unload(assemblyManifest.AssemblyManifestId));
    }

    internal void Register(RoamingLifecycle lifecycle)
    {
        if (!_lifecycles.TryAdd(lifecycle.RoamingType, lifecycle))
        {
            throw new InvalidOperationException(
                $"RoamingType {lifecycle.RoamingType} already has a RoamingLifecycle '{_lifecycles[lifecycle.RoamingType].GetType()}' on scene '{scene.SceneType}'; '{lifecycle.GetType()}' cannot be registered.");
        }
    }

    private void Unload(long assemblyManifestId)
    {
        if (_manifestRoamingTypes.Remove(assemblyManifestId, out var roamingTypes))
        {
            foreach (var roamingType in roamingTypes)
            {
                _lifecycles.Remove(roamingType);
            }
        }
    }

    #endregion

    /// <summary>
    /// 尝试获取指定 roamingId 的漫游上下文。
    /// </summary>
    public bool TryGet(long roamingId, out RoamingContext context)
    {
        return _contexts.TryGetValue(roamingId, out context);
    }

    /// <summary>
    /// 把 Session 绑定到 roamingId 对应的上下文，不存在时创建。
    /// </summary>
    internal RoamingContext Bind(Session session, long roamingId, int keepAliveMs)
    {
        ObjectDisposedException.ThrowIf(_isClosed, this);
        ArgumentOutOfRangeException.ThrowIfZero(roamingId);

        var bound = session.RoamingContext;

        if (bound != null)
        {
            if (bound.RoamingId == roamingId)
            {
                bound.KeepAliveMs = keepAliveMs;
                return bound;
            }

            // 一个 Session 同时只绑定一个 roamingId，切换身份前先关闭原来的上下文。
            bound.Close();
        }

        if (_contexts.TryGetValue(roamingId, out var context))
        {
            context.Rebind(session);
            context.KeepAliveMs = keepAliveMs;
            return context;
        }

        context = new RoamingContext(scene, roamingId, session) { KeepAliveMs = keepAliveMs };
        _contexts.Add(roamingId, context);
        return context;
    }

    internal void Remove(RoamingContext context)
    {
        _contexts.Remove(context.RoamingId);
    }

    /// <summary>
    /// 到某个 Scene 的连接断开了。
    /// </summary>
    internal void OnPeerSessionClosed(uint sceneId)
    {
        foreach (var context in _contexts.Values.ToArray())
        {
            context.OnPeerSessionClosed(sceneId);
        }
    }

    /// <summary>
    /// 关闭全部上下文并等待目标端确认；之后不再接受新的绑定。
    /// </summary>
    internal async FTask CloseAsync()
    {
        _isClosed = true;
        AssemblyLifecycle.Remove(this);

        // 先让每个上下文都把 CloseRoute 发出去，再逐个等待确认。
        var closing = _contexts.Values.ToArray().Select(context => context.CloseAsync()).ToArray();

        foreach (var close in closing)
        {
            await close;
        }
    }

    /// <summary>
    /// 关闭全部上下文，不等待目标端确认；之后不再接受新的绑定。
    /// </summary>
    internal void Close()
    {
        CloseAsync().Coroutine();
    }
}

