namespace Fantasy;

/// <summary>
/// Fantasy框架运行配置。
/// </summary>
public sealed class FantasyConfig
{
    private readonly NetworkConfig _network = new();
    private readonly SessionConfig _session = new();
    private readonly RoamingConfig _roaming = new();
    private readonly DiscoveryConfig _discovery = new();

    // 配置文件里把这几节写成 null 时按省略处理，使用默认值。
    public NetworkConfig Network { get => _network; init => _network = value ?? new(); }

    public SessionConfig Session { get => _session; init => _session = value ?? new(); }

    public RoamingConfig Roaming { get => _roaming; init => _roaming = value ?? new(); }

    public DiscoveryConfig Discovery { get => _discovery; init => _discovery = value ?? new(); }

    public ServerConfig Server { get; init; } = new();

    /// <summary>
    /// 实体 Id 里时间的起点（Unix 秒），配置文件里的 entityIdEpoch。
    /// </summary>
    public long EntityIdEpoch { get; init; } = Fantasy.IdFactory.EntityIdStruct.DefaultEpoch;
}
