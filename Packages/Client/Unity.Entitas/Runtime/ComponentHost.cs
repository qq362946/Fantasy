using System;
using Fantasy.Entitas;

namespace Fantasy.Entitas
{
    /// <summary>
    /// 自己不是 <see cref="Entity"/>、但可以挂组件的对象（Scene）。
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
    /// Scene 用来挂组件的根实体：Scene 的组件都是这个实体的组件，它销毁时组件一起销毁。
    /// 组件里用 <see cref="Entity.GetHost{T}"/> 拿到所属的 Scene。
    /// </summary>
    public sealed class ComponentRoot : Entity
    {
        /// <summary>
        /// 这个根实体所属的 Scene。
        /// </summary>
        public IEntity Host { get; private set; }

        // 第一次挂组件时才创建，没用到组件的 Scene 不付成本。
        internal static ComponentRoot Get(ref ComponentRoot root, Scene scene, bool create)
        {
            if (root is { IsDisposed: false })
            {
                return root;
            }

            if (!create)
            {
                return null;
            }

            if (scene.IsDisposed)
            {
                Log.Error("Scene: cannot add a component to a disposed object");
                return null;
            }

            // 不走对象池：Host 不用在销毁时清掉，组件的 Destroy 系统里还能拿到它。
            root = Create<ComponentRoot>(scene, false);
            root.Host = scene;
            return root;
        }
    }
}

namespace Fantasy
{
    /// <summary>
    /// Scene 的组件操作，用法和 <see cref="Entity"/> 上的同名方法一样。
    /// </summary>
    public static class ComponentHostExtensions
    {
        public static T AddComponent<T>(this IComponentHost host, bool isPool = true) where T : Entity, new()
        {
            return host.GetComponentRoot(true)?.AddComponent<T>(isPool);
        }

        public static T AddComponent<T>(this IComponentHost host, long id, bool isPool = true) where T : Entity, new()
        {
            return host.GetComponentRoot(true)?.AddComponent<T>(id, isPool);
        }

        public static Entity AddComponent(this IComponentHost host, Type type, bool isPool = true)
        {
            return host.GetComponentRoot(true)?.AddComponent(type, isPool);
        }

        public static bool AddComponent(this IComponentHost host, Entity component)
        {
            return host.GetComponentRoot(true)?.AddComponent(component) ?? false;
        }

        public static bool HasComponent<T>(this IComponentHost host) where T : Entity
        {
            return host.GetComponentRoot(false)?.HasComponent<T>() ?? false;
        }

        public static bool HasComponent(this IComponentHost host, Type type)
        {
            return host.GetComponentRoot(false)?.HasComponent(type) ?? false;
        }

        public static T GetComponent<T>(this IComponentHost host) where T : Entity
        {
            return host.GetComponentRoot(false)?.GetComponent<T>();
        }

        public static T GetComponent<T>(this IComponentHost host, long id) where T : Entity, IMultiComponent
        {
            return host.GetComponentRoot(false)?.GetComponent<T>(id);
        }

        public static Entity GetComponent(this IComponentHost host, Type type)
        {
            return host.GetComponentRoot(false)?.GetComponent(type);
        }

        public static T GetOrAddComponent<T>(this IComponentHost host, bool isPool = true) where T : Entity, new()
        {
            return host.GetComponentRoot(true)?.GetOrAddComponent<T>(isPool);
        }

        public static void RemoveComponent<T>(this IComponentHost host, bool isDispose = true) where T : Entity
        {
            host.GetComponentRoot(false)?.RemoveComponent<T>(isDispose);
        }

        public static void RemoveComponent<T>(this IComponentHost host, long id, bool isDispose = true) where T : Entity, IMultiComponent
        {
            host.GetComponentRoot(false)?.RemoveComponent<T>(id, isDispose);
        }

        public static void RemoveComponent(this IComponentHost host, Entity component, bool isDispose = true)
        {
            host.GetComponentRoot(false)?.RemoveComponent(component, isDispose);
        }
    }
}
