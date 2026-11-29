namespace Fantasy.ConfigTable;

/// <summary>
/// 机器配置。
/// </summary>
public sealed class MachineConfig
{
    public uint Id { get; init; }

    /// <summary>供客户端连接的公网IP。</summary>
    public string OuterIP { get; init; } = string.Empty;

    /// <summary>外网监听绑定IP。</summary>
    public string OuterBindIP { get; init; } = string.Empty;

    /// <summary>服务器内部通信监听绑定IP。</summary>
    public string InnerBindIP { get; init; } = string.Empty;
}
