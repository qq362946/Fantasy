namespace Fantasy.ProtocolExport.Models;

public sealed record CodeGenerationInfo(
    List<CodeGenerationTarget> CodeGenerationTarget, bool ReadClient, bool ReadServer);