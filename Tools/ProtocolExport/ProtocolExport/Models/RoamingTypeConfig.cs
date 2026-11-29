using System.Text.Json.Serialization;
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider adding the 'required' modifier or declaring as nullable.

namespace Fantasy.ProtocolExport.Models;

public sealed class RoamingTypeConfig
{
    [JsonPropertyName("name"), JsonRequired]
    public string Name { get; set; }

    [JsonPropertyName("value"), JsonRequired]
    public int Value { get; set; }
}