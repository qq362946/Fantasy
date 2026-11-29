using Fantasy.Entitas;

namespace Fantasy;

/// <summary>
/// Scene、Session 的组件操作，用法和 <see cref="Entity"/> 上的同名方法一样。
/// </summary>
public static class ComponentHostExtensions
{
    public static T AddComponent<T>(this IComponentHost host, bool isPool = true) where T : Entity, new()
    {
        return host.GetComponentRoot(true)?.AddComponent<T>(isPool);
    }

    public static T AddComponent<T>(this IComponentHost host, UInt128 id, bool isPool = true) where T : Entity, new()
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

    public static T GetComponent<T>(this IComponentHost host, UInt128 id) where T : Entity, IMultiComponent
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

    public static void RemoveComponent<T>(this IComponentHost host, UInt128 id, bool isDispose = true) where T : Entity, IMultiComponent
    {
        host.GetComponentRoot(false)?.RemoveComponent<T>(id, isDispose);
    }

    public static void RemoveComponent(this IComponentHost host, Entity component, bool isDispose = true)
    {
        host.GetComponentRoot(false)?.RemoveComponent(component, isDispose);
    }
}
