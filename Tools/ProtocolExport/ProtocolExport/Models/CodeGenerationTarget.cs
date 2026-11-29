namespace Fantasy.ProtocolExport.Models;

[Flags]
public enum Destination : byte
{
    None = 0,
    Client = 1,
    Server = 1 << 1,
    All = Client | Server,
}

public sealed record CodeGenerationTarget(
    Destination Destination, string Language, string OutputDirectory);