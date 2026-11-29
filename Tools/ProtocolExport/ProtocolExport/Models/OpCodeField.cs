using System.Text.Json.Serialization;

namespace Fantasy.ProtocolExport;

public sealed class OpCode(string name, uint value)
{
    [JsonPropertyName("name"), JsonRequired]
    public string Name { get; set; } = name;

    [JsonPropertyName("value"), JsonRequired]
    public uint Value { get; set; } = value;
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