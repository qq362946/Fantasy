using System.Runtime.CompilerServices;

namespace Fantasy.Roaming;

/// <summary>
/// 漫游相关的扩展方法。
/// </summary>
public static class TerminusHelper
{
    /// <summary>
    /// 获取实体通过 <see cref="Terminus.BindEntity"/> 绑定的 Terminus；没有绑定时返回 null。
    /// </summary>
    /// <param name="entity">业务实体。</param>
    /// <param name="scene">实体所在的 Scene。</param>
    public static Terminus GetTerminus(this IEntity entity, Scene scene)
    {
        return scene.TerminusScheduler.TryGet(entity, out var terminus) ? terminus : null;
    }

    /// <summary>
    /// 获取实体通过 <see cref="Terminus.BindEntity"/> 绑定的 Terminus；没有绑定时返回 null。
    /// 在实体的 DestroySystem 里也可以调用。
    /// </summary>
    public static Terminus GetTerminus(this Fantasy.Entitas.Entity entity)
    {
        var scene = entity.Scene;
        return scene == null ? null : entity.GetTerminus(scene);
    }

    /// <summary>
    /// 获取 roamingId 对应的 Terminus。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="roamingId">漫游 Id。</param>
    /// <param name="terminus">找到时返回 Terminus。</param>
    /// <returns>是否找到。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryGetTerminus(this Scene scene, long roamingId, out Terminus terminus)
    {
        return scene.TerminusScheduler.TryGet(roamingId, out terminus);
    }

    /// <summary>
    /// 获取实体通过 <see cref="Terminus.BindEntity"/> 绑定的 Terminus。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="entity">业务实体。</param>
    /// <param name="terminus">找到时返回 Terminus。</param>
    /// <returns>是否找到。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryGetTerminus(this Scene scene, IEntity entity, out Terminus terminus)
    {
        return scene.TerminusScheduler.TryGet(entity, out terminus);
    }
}
