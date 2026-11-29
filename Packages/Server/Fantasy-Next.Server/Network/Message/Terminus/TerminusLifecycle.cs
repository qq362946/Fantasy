using Fantasy.Tasks;

namespace Fantasy.Roaming;

/// <summary>
/// 一个 roamingType 的 Terminus 生命周期回调。继承它、声明 <see cref="RoamingType"/>、重写用得到的方法，
/// 再标上 <see cref="Fantasy.Assembly.CollectibleAttribute"/>（可以指定 Scene），框架加载程序集时自动注册。
/// 同一个 Scene 上每个 roamingType 只能有一个；实例由框架创建并在所有 Terminus 之间共用，不要在里面保存单个 Terminus 的状态。
/// </summary>
public abstract class TerminusLifecycle
{
    /// <summary>
    /// 这个类负责哪一个 roamingType。
    /// </summary>
    public abstract int RoamingType { get; }

    /// <summary>
    /// 源端打开路由、Terminus 在当前 Scene 新建时调用；通常在这里创建玩家实体并调用 <see cref="Terminus.BindEntity"/>。
    /// 只表示新建：被另一个上下文接管走 <see cref="OnTakeover"/>，从别的 Scene 传送过来走 <see cref="OnTransferIn"/>。
    /// </summary>
    /// <param name="terminus">刚新建的 Terminus。</param>
    /// <param name="args">源端调用 OpenRoute 时传入的参数；没有传时为 null。</param>
    protected internal virtual async FTask OnCreate(Terminus terminus, byte[] args) => await FTask.CompletedTask;

    /// <summary>
    /// 已有的 Terminus 被另一个上下文接管时调用（玩家没下线又从别的 Gate 登录）。
    /// Terminus 和它关联的实体都保持不变，只是换了归属；通常在这里给新连接补发全量状态。
    /// </summary>
    /// <param name="terminus">被接管的 Terminus。</param>
    /// <param name="args">新的源端调用 OpenRoute 时传入的参数；没有传时为 null。</param>
    protected internal virtual async FTask OnTakeover(Terminus terminus, byte[] args) => await FTask.CompletedTask;

    /// <summary>
    /// 客户端在保活期内重连时调用。路由没有任何变化，通常在这里给客户端补发全量状态。
    /// </summary>
    protected internal virtual async FTask OnResume(Terminus terminus) => await FTask.CompletedTask;

    /// <summary>
    /// Terminus 即将传送到另一个 Scene 时调用：源端已经暂停这条路由，此前转发来的消息都已到达。
    /// 在这里把要带走的数据写入 <see cref="Terminus.TransferPayload"/>。
    /// </summary>
    protected internal virtual async FTask OnTransferOut(Terminus terminus, UInt128 targetScenePeerId) => await FTask.CompletedTask;

    /// <summary>
    /// 传送失败、Terminus 留在当前 Scene 时调用：目标 Scene 拒绝了，或者传送途中出了异常。
    /// 此时实体的 TransferOut 系统和 <see cref="OnTransferOut"/> 可能已经执行过，在这里把离开前做的收尾撤销（例如重新进入视野）。
    /// 方法完成后，传送期间排队的消息才会按序发回当前 Scene。
    /// </summary>
    /// <param name="terminus">没有传送成功的 Terminus。</param>
    /// <param name="errorCode">失败原因，<see cref="FrameworkErrorCode"/> 中的错误码；与 <see cref="Terminus.Transfer"/> 的返回值相同。</param>
    protected internal virtual async FTask OnTransferFailed(Terminus terminus, uint errorCode) => await FTask.CompletedTask;

    /// <summary>
    /// Terminus 从另一个 Scene 传送到当前 Scene 时调用。
    /// 原来绑定的实体标了 [EntitySerialize(Transfer = true)] 时，框架已经把它还原并绑定好了（<see cref="Terminus.Entity"/>），不需要再处理；
    /// 否则在这里用带过来的数据重建实体并调用 <see cref="Terminus.BindEntity"/>。
    /// </summary>
    /// <param name="terminus">刚传送过来的 Terminus。</param>
    /// <param name="payload">原 Scene 在 <see cref="OnTransferOut"/> 里写入 <see cref="Terminus.TransferPayload"/> 的数据；没有写时为 null。</param>
    protected internal virtual async FTask OnTransferIn(Terminus terminus, byte[] payload) => await FTask.CompletedTask;

    /// <summary>
    /// Terminus 即将离开当前 Scene 时调用；方法完成后 Terminus 才会被销毁。
    /// </summary>
    protected internal virtual async FTask OnDispose(Terminus terminus, TerminusDisposeReason reason) => await FTask.CompletedTask;
}
