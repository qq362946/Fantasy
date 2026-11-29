namespace Fantasy.Entitas;

/// <summary>
/// 自己不是 <see cref="Entity"/>、但可以挂组件的对象（Scene、Session）。
/// 组件实际挂在一个隐藏的根实体 <see cref="ComponentRoot"/> 下，组件操作见 <see cref="Fantasy.ComponentHostExtensions"/>。
/// </summary>
public interface IComponentHost : IEntity
{
    /// <summary>
    /// 框架内部使用：取这个对象的根实体。
    /// </summary>
    /// <param name="create">还没有时是否创建；不创建、或对象已经销毁时返回 null</param>
    ComponentRoot GetComponentRoot(bool create);
}

/// <summary>
/// Scene、Session 用来挂组件的根实体：它们的组件都是这个实体的组件，它销毁时组件一起销毁。
/// 组件里用 <see cref="Entity.GetHost{T}"/> 拿到所属的 Scene 或 Session。
/// </summary>
public sealed class ComponentRoot : Entity
{
    /// <summary>
    /// 这个根实体所属的 Scene 或 Session。
    /// </summary>
    public IEntity Host { get; private set; }

    // 第一次挂组件时才创建，没用到组件的 Scene / Session 不付成本。
    internal static ComponentRoot Get(ref ComponentRoot root, IEntity host, Scene scene, bool create)
    {
        if (root is { IsDisposed: false })
        {
            return root;
        }

        if (!create)
        {
            return null;
        }

        if (host.IsDisposed || scene == null || scene.IsDisposed)
        {
            Log.Error($"{host.GetType().Name}: cannot add a component to a disposed object");
            return null;
        }

        // 不走对象池：Host 不用在销毁时清掉，组件的 Destroy 系统里还能拿到它。
        root = Create<ComponentRoot>(scene, false);
        root.Host = host;
        return root;
    }
}
