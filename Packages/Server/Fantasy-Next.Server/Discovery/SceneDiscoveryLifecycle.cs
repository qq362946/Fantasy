using Fantasy.Assembly;
using Fantasy.Tasks;

namespace Fantasy.Discovery;

/// <summary>
/// Scene 上线、下线的通知。继承它、重写用得到的方法，再标上 <see cref="CollectibleAttribute"/>
/// （不写 Scene 表示所有 Scene，也可以写成 [Collectible("Gate")] 只用于某种 Scene），框架自动调用。
/// 同一种 Scene 只能有一个；没有提供时什么也不做。
/// <para>框架为每个 Scene 创建一个实例，可以在字段里保存这个 Scene 自己的状态，比如可用的 Map 列表。</para>
/// <para>新实例（Scene 启动时、热重载之后）先对目录里已有的每个 Scene（包括自己）各收到一次 OnSceneAdded，
/// 之后每有 Scene 上线、下线再调用，所以不管启动顺序如何、有没有热重载，实例都能知道全部 Scene。
/// 同一个 SceneId 换了实例（地址或 Epoch 变化）时，先 OnSceneRemoved 旧的，再 OnSceneAdded 新的。</para>
/// <para>热重载换成新实例、或者程序集被卸载时，旧实例会先收到 OnReplaced，在那里停掉它自己的定时器。</para>
/// <para>只用配置表和打开服务发现时调用方式一样。都在 Scene 的线程上调用，框架不等待它们完成。</para>
/// </summary>
public abstract class SceneDiscoveryLifecycle
{
    /// <summary>
    /// 一个 Scene 出现在目录里。
    /// </summary>
    /// <param name="scene">收到通知的本地 Scene，用它发消息。</param>
    /// <param name="endpoint">上线的 Scene；用 endpoint.PeerId 给它发消息。</param>
    protected internal virtual async FTask OnSceneAdded(Scene scene, SceneEndpoint endpoint) => await FTask.CompletedTask;

    /// <summary>
    /// 一个 Scene 从目录里消失。调用前连向它的连接已经断开，进行中的调用已经失败。
    /// </summary>
    /// <param name="scene">收到通知的本地 Scene。</param>
    /// <param name="endpoint">下线的 Scene。</param>
    protected internal virtual async FTask OnSceneRemoved(Scene scene, SceneEndpoint endpoint) => await FTask.CompletedTask;

    /// <summary>
    /// 这个实例不再使用了：热重载换成了新实例，或者它所在的程序集被卸载。在这里停掉自己启动的定时器、释放自己持有的资源。
    /// 先调用它，再把已知的 Scene 补发给新实例。Scene 关闭时不调用：Scene 的定时器等资源会随 Scene 一起释放。
    /// </summary>
    /// <param name="scene">这个实例所属的 Scene。</param>
    protected internal virtual async FTask OnReplaced(Scene scene) => await FTask.CompletedTask;
}

/// <summary>
/// 一个 Scene 上的 <see cref="SceneDiscoveryLifecycle"/>：程序集加载、热重载时重新创建；
/// 记着这个 Scene 已经知道的全部 Scene，换了新实例时补发给它。只在 Scene 的线程上使用。
/// </summary>
internal sealed class SceneDiscoveryScheduler(Scene scene) : IAssemblyLifecycle
{
    // 每个程序集提供的生命周期；合计超过一个是配置错误。
    private readonly Dictionary<long, List<SceneDiscoveryLifecycle>> _manifestLifecycles = new();
    private readonly Dictionary<uint, SceneEndpoint> _known = new();
    private SceneDiscoveryLifecycle _lifecycle;
    private bool _isClosed;

    internal async FTask<SceneDiscoveryScheduler> Initialize()
    {
        await AssemblyLifecycle.Add(this);
        return this;
    }

    public Task OnLoad(AssemblyManifest assemblyManifest)
    {
        return AssemblyLifecycle.RunOnContext(scene.Context, () =>
        {
            // 重载时先摘掉这个程序集上一次提供的。
            _manifestLifecycles[assemblyManifest.AssemblyManifestId] = assemblyManifest.CreateCollected<SceneDiscoveryLifecycle>(scene.SceneType).ToList();
            Resolve();
        });
    }

    public Task OnUnload(AssemblyManifest assemblyManifest)
    {
        return AssemblyLifecycle.RunOnContext(scene.Context, () =>
        {
            _manifestLifecycles.Remove(assemblyManifest.AssemblyManifestId);
            Resolve();
        });
    }

    private void Resolve()
    {
        var lifecycles = _manifestLifecycles.Values.SelectMany(static list => list).ToList();

        if (lifecycles.Count > 1)
        {
            throw new InvalidOperationException(
                $"Scene '{scene.SceneType}' has {lifecycles.Count} SceneDiscoveryLifecycle classes, only one is allowed: {string.Join(", ", lifecycles.Select(static lifecycle => lifecycle.GetType().FullName))}");
        }

        var lifecycle = lifecycles.FirstOrDefault();

        if (ReferenceEquals(lifecycle, _lifecycle))
        {
            return;
        }

        // 先让旧实例收尾（比如停掉它的定时器），再通知新实例，免得新旧两份同时工作。
        var previous = _lifecycle;
        _lifecycle = lifecycle;

        if (previous != null)
        {
            Call(previous, old => old.OnReplaced(scene));
        }

        // 新实例不知道之前发生过什么：把这个 Scene 已经知道的 Scene 补发给它。Scene 启动时这里还是空的，由目录补发全量。
        foreach (var endpoint in _known.Values.ToList())
        {
            Added(endpoint);
        }
    }

    /// <summary>
    /// 目录变化，由 Scene.OnSceneDirectoryChanged 调用。replay 为 true 时 added 是 Scene 启动时补发的全量。
    /// </summary>
    internal void Apply(List<SceneEndpoint> removed, List<SceneEndpoint> added, bool replay)
    {
        if (_isClosed)
        {
            return;
        }

        if (replay)
        {
            _known.Clear();
        }

        if (removed != null)
        {
            foreach (var endpoint in removed)
            {
                _known.Remove(endpoint.SceneId);
                Call(_lifecycle, lifecycle => lifecycle.OnSceneRemoved(scene, endpoint));
            }
        }

        if (added != null)
        {
            foreach (var endpoint in added)
            {
                _known[endpoint.SceneId] = endpoint;
                Added(endpoint);
            }
        }
    }

    internal void Close()
    {
        _isClosed = true;
        AssemblyLifecycle.Remove(this);
    }

    private void Added(SceneEndpoint endpoint)
    {
        Call(_lifecycle, lifecycle => lifecycle.OnSceneAdded(scene, endpoint));
    }

    private static void Call(SceneDiscoveryLifecycle lifecycle, Func<SceneDiscoveryLifecycle, FTask> call)
    {
        if (lifecycle == null)
        {
            return;
        }

        // 重写的方法不一定是 async 的，同步抛出的异常也要接住，不让它打断后面的通知。
        try
        {
            call(lifecycle).Coroutine();
        }
        catch (Exception e)
        {
            Log.Error(e);
        }
    }
}
