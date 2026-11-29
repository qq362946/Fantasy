namespace Fantasy;

/// <summary>
/// 漫游配置
/// </summary>
public sealed class RoamingConfig
{
    private const int DefaultMigrateTimeout = 10000;
    private const int DefaultMaxPendingPackets = 256;

    /// <summary>
    /// 一次传送（或绑定实体）最多等待多少毫秒，超过后这条路由视为损坏，默认10000；小于等于0时使用默认值。
    /// </summary>
    public int MigrateTimeout { get; set; } = DefaultMigrateTimeout;

    /// <summary>
    /// 传送期间每条路由最多排队多少个包，超过后这条路由视为损坏，默认256；小于等于0时使用默认值。
    /// </summary>
    public int MaxPendingPackets { get; set; } = DefaultMaxPendingPackets;
}
