using Fantasy.Tasks;

namespace Fantasy.Roaming;

/// <summary>
/// 源端（Gate）上一个 roamingType 的路由通知。继承它、声明 <see cref="RoamingType"/>、重写用得到的方法，
/// 再标上 <see cref="Fantasy.Assembly.CollectibleAttribute"/>（可以指定 Scene），框架加载程序集时自动注册。
/// 同一个 Scene 上每个 roamingType 只能有一个；实例由框架创建并在所有上下文之间共用，不要在里面保存单个上下文的状态。
/// 框架不等待这些方法完成。
/// </summary>
public abstract class RoamingLifecycle
{
    /// <summary>
    /// 这个类负责哪一个 roamingType。
    /// </summary>
    public abstract int RoamingType { get; }

    /// <summary>
    /// 这个 roamingType 的路由损坏时调用。路由仍留在上下文里（HasRoute 为 false），框架不会自动恢复：
    /// 在这里决定重新 OpenRoute、CloseRoute，还是让玩家下线。
    /// </summary>
    protected internal virtual async FTask OnRouteBroken(RoamingContext context, RoamingRouteBrokenReason reason) => await FTask.CompletedTask;

    /// <summary>
    /// 这个 roamingType 的 Terminus 被另一个上下文接管时调用（玩家从别的 Gate 登录了）。
    /// 这条路由已经从上下文里摘除；最后一条路由也被接管后，上下文和它的 Session 会被关闭。
    /// </summary>
    protected internal virtual async FTask OnEvicted(RoamingContext context) => await FTask.CompletedTask;
}
