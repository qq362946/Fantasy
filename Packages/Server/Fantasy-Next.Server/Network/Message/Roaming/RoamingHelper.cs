using System.Runtime.CompilerServices;
using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

/// <summary>
/// 漫游相关的扩展方法。
/// </summary>
public static class RoamingHelper
{
    /// <summary>
    /// 把 Session 绑定到 roamingId 对应的漫游上下文；首次登录和断线重连都调用这一个方法。
    /// </summary>
    /// <param name="session">要绑定的 Session。</param>
    /// <param name="roamingId">业务层定义的稳定身份，不能为 0。</param>
    /// <param name="keepAliveMs">Session 断开后保留上下文的毫秒数；小于等于 0 表示立即关闭。</param>
    /// <returns>与该 roamingId 关联的漫游上下文。</returns>
    public static FTask<RoamingContext> BindRoaming(this Session session, long roamingId, int keepAliveMs = 180_000)
    {
        ObjectDisposedException.ThrowIf(session.IsDisposed, session);
        return FTask<RoamingContext>.FromResult(session.Scene.RoamingScheduler.Bind(session, roamingId, keepAliveMs));
    }

    /// <summary>
    /// 获取 roamingId 对应的漫游上下文。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="roamingId">漫游 Id。</param>
    /// <param name="context">找到时返回漫游上下文。</param>
    /// <returns>是否找到。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryGetRoaming(this Scene scene, long roamingId, out RoamingContext context)
    {
        return scene.RoamingScheduler.TryGet(roamingId, out context);
    }
}
