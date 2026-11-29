using Fantasy.Stream;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

internal enum RoamingRouteState
{
    /// <summary>
    /// 已向目标 Scene 发出 OpenRoute，还没有收到结果。
    /// </summary>
    Opening,
    /// <summary>
    /// 目标端已就绪，可以使用。
    /// </summary>
    Active,
    /// <summary>
    /// 目标端正在传送到另一个 Scene：消息先排队，提交或取消后放行。
    /// </summary>
    Migrating,
    /// <summary>
    /// 目标端已经不可达，需要重新 OpenRoute。
    /// </summary>
    Broken,
    /// <summary>
    /// 已从上下文中摘除。
    /// </summary>
    Closed
}

/// <summary>
/// 源端一个 roamingType 到目标 Terminus 的路由。只由 <see cref="RoamingContext"/> 持有，不对外暴露。
/// </summary>
internal sealed class RoamingRoute : IObjectPool
{
    /// <summary>
    /// 这条路由对应的漫游类型。
    /// </summary>
    public int RoamingType;

    /// <summary>
    /// 业务消息的目标地址：Terminus 关联的实体；没有关联实体时就是 Terminus。
    /// </summary>
    public UInt128 TerminusPeerId;

    /// <summary>
    /// Terminus 自身的地址，框架的控制消息发往这里。
    /// </summary>
    public UInt128 ControlPeerId;

    /// <summary>
    /// Terminus 当前所在的目标 Scene 地址。
    /// </summary>
    public UInt128 ScenePeerId;

    /// <summary>
    /// 路由地址的版本号，与目标端对齐。
    /// </summary>
    public uint Version;

    public RoamingRouteState State;

    /// <summary>
    /// 迁移超时定时器。
    /// </summary>
    public long MigrateTimerId;

    /// <summary>
    /// 迁移期间排队的包：已经打好，只差目标地址。
    /// </summary>
    public readonly List<NetworkPackStream> Pending = new();

    /// <summary>
    /// 等待迁移结束的调用方。
    /// </summary>
    public readonly List<FTask> Waiters = new();

    public bool IsRented { get; set; }

    /// <summary>
    /// 路由是否指向一个存活的 Terminus（包括正在传送途中的）。
    /// </summary>
    public bool IsLive => State is RoamingRouteState.Active or RoamingRouteState.Migrating;

    public void Return()
    {
        RoamingType = 0;
        TerminusPeerId = 0;
        ControlPeerId = 0;
        ScenePeerId = 0;
        Version = 0;
        MigrateTimerId = 0;
        State = RoamingRouteState.Closed;
        ObjectPool<RoamingRoute>.Return(this);
    }
}
