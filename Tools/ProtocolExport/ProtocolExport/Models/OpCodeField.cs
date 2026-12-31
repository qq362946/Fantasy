using System.Text.Json.Serialization;

namespace Fantasy.ProtocolExport;

public sealed class OpCode(string name, uint value)
{
    [JsonPropertyName("name"), JsonRequired]
    public string Name { get; set; } = name;

    [JsonPropertyName("value"), JsonRequired]
    public uint Value { get; set; } = value;

    /// <summary>
    /// Outer 响应里自动加的 ErrorCode 字段的 ProtoBuf 编号。第一次导出时定下来，之后不再变；不是 Outer 响应时为 0，不写进文件。
    /// </summary>
    [JsonPropertyName("errorCode"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ErrorCode { get; set; }
}

/// <summary>
/// OpCode字段信息
/// </summary>
public sealed record OpCodeField(string Name)
{
    /// <summary>
    /// 消息名称
    /// </summary>
    public readonly string Name = Name;

    /// <summary>
    /// OpCode 数值
    /// </summary>
    public uint Code;
}