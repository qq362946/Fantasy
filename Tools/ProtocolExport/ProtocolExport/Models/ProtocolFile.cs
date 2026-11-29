namespace Fantasy.ProtocolExport.Models;

public enum SerializationLibrary
{
    None = 0,
    ProtoBuf = 1,
    MemoryPack = 2
}

public sealed class ProtocolFile
{
    public SerializationLibrary SerializationLibrary { get; init; }

    public readonly List<EnumDefinition> Enums = new List<EnumDefinition>();
    public readonly List<OpCodeField> OpCodeFields = new List<OpCodeField>();
    public readonly Dictionary<string, MessageDefinition> Messages = new Dictionary<string, MessageDefinition>();
}
