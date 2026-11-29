using Fantasy.Assembly;
using Fantasy.Tasks;

namespace Fantasy;

/// <summary>
/// Scene 创建和销毁时的回调。继承它、重写用得到的方法，再标上 <see cref="CollectibleAttribute"/>
/// （不写 Scene 表示所有 Scene，也可以写成 [Collectible("Map")] 只用于某种 Scene），框架自动调用。
/// 同一种 Scene 只能有一个；没有提供时什么也不做。
/// <para>两个方法都在 Scene 自己的线程上调用，框架等它们完成。</para>
/// <para>实例在每次调用时按当前加载的程序集创建（热重载后 OnDestroy 调用的是新版本），不要在字段里保存状态，
/// 这个 Scene 自己的状态放在 Scene 的组件上。</para>
/// </summary>
public abstract class SceneLifecycle
{
    /// <summary>
    /// Scene 初始化完成后调用：定时器、事件、协程锁、数据库、PeerMessenger 都已经可以用。
    /// 这时 Scene 还没有开始监听网络、也没有加入 Scene 目录，所以不会收到客户端和其他 Scene 的消息；
    /// 自己主动发出的调用可以正常收到回复。完成之后 Scene 才开始监听、对外可见。
    /// 抛出异常时 Scene 创建失败，服务器启动失败。
    /// </summary>
    protected internal virtual async FTask OnCreate(Scene scene) => await FTask.CompletedTask;

    /// <summary>
    /// Scene 关闭时最先调用：网络、定时器、数据库、PeerMessenger 都还能用，可以在这里保存数据、通知其他 Scene。
    /// 完成之后框架再关闭漫游、网络和其他调度器。抛出的异常只记日志，不影响关闭。OnCreate 没有成功的 Scene 不会调用。
    /// 框架会一直等它完成，不要在这里无限期等待。
    /// </summary>
    protected internal virtual async FTask OnDestroy(Scene scene) => await FTask.CompletedTask;

    private sealed class DefaultLifecycle : SceneLifecycle { }

    private static readonly SceneLifecycle Default = new DefaultLifecycle();

    /// <summary>
    /// 从所有已注册的程序集里找这种 Scene 的 SceneLifecycle；没有时用默认的，多于一个时抛异常（配置错误，启动时就暴露）。
    /// </summary>
    internal static SceneLifecycle Find(Scene scene)
    {
        var lifecycles = AssemblyManifest.Manifests.Values
            .SelectMany(manifest => manifest.CreateCollected<SceneLifecycle>(scene.SceneType))
            .ToList();

        return lifecycles.Count switch
        {
            0 => Default,
            1 => lifecycles[0],
            _ => throw new InvalidOperationException(
                $"Scene '{scene.SceneType}' has {lifecycles.Count} SceneLifecycle classes, only one is allowed: {string.Join(", ", lifecycles.Select(static lifecycle => lifecycle.GetType().FullName))}")
        };
    }
}
