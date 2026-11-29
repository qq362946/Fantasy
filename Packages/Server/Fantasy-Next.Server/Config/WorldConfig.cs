using System.Text.Json.Serialization;

namespace Fantasy.ConfigTable;

/// <summary>
/// World配置。
/// </summary>
public sealed class WorldConfig
{
    public uint Id { get; init; }

    /// <summary>所属Namespace；本地配置模式下可为0。</summary>
    public uint NamespaceId { get; init; }

    /// <summary>所属WorldGroup；本地配置模式下可为0。</summary>
    public uint GroupId { get; init; }
    public string WorldName { get; init; } = string.Empty;
    public DatabaseConfig[] Databases { get; init; } = [];

    /// <summary>未指定默认数据库时使用第一条；没有数据库配置时为null。</summary>
    [JsonIgnore]
    public DatabaseConfig DefaultDatabase => Databases.FirstOrDefault(database => database.IsDefault)
                                             ?? Databases.FirstOrDefault();
}
