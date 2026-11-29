namespace Fantasy.ConfigTable;

/// <summary>
/// World数据库配置。
/// </summary>
public sealed class DatabaseConfig
{
    public string DbType { get; init; } = string.Empty;
    public string DbName { get; init; } = string.Empty;
    public string DbConnection { get; init; } = string.Empty;
    public bool IsDefault { get; init; }
}
