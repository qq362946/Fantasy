using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Fantasy.Network.Message;
using Fantasy.ProtocolExport.Models;

#pragma warning disable CS8601 // Possible null reference assignment.

namespace Fantasy.ProtocolExport;

public sealed class OpCodeCacheRuntime
{
    private const uint MaxIndex = 0x7FFFFF;
    
    private readonly string _opCodeCacheFile;

    private readonly ProtocolScope _protocolScope;
    private readonly IOpCodeTypeHandler _opCodeTypeHandler;
    
    private readonly Dictionary<string, uint> _existingCodes = [];
    private readonly Dictionary<uint, string> _existingCodeOwners = [];
    private readonly Dictionary<string, uint> _assignedCodes = [];
    private readonly Dictionary<uint, string> _assignedOwners = [];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public OpCodeCacheRuntime(string protocolDirectory, ProtocolScope protocolScope)
    {
        _protocolScope = protocolScope;
        _opCodeTypeHandler = ProtocolScope.Outer == protocolScope
            ? new OuterOpCodeTypeHandler()
            : new InnerOpCodeTypeHandler();
        
        _opCodeCacheFile = Path.Combine(protocolDirectory, $"{protocolScope.ToString()}.Cache");

        if (!File.Exists(_opCodeCacheFile))
        {
            return;
        }
        
        List<OpCode>? opCodes = null;
            
        try
        {
            opCodes = JsonSerializer.Deserialize<List<OpCode>>(File.ReadAllText(_opCodeCacheFile), JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new JsonException(
                $"JSON格式错误，文件: '{_opCodeCacheFile}'。{Environment.NewLine}{ex.Message}", ex);
        }

        if (opCodes is null)
        {
            throw new JsonException($"OpCode.Cache must contain a JSON array: {_opCodeCacheFile}");
        }

        foreach (var opCode in opCodes)
        {
            _existingCodes.Add(opCode.Name, opCode.Value);
            _existingCodeOwners.Add(opCode.Value, opCode.Name);
        }
    }

    public OpCodeField Generate(MessageDefinition message)
    {
        var opCodeField = new OpCodeField(message.Name);
        
        if (_existingCodes.TryGetValue(message.Name, out var existingCode))
        {
            opCodeField.Code = existingCode;
            _assignedCodes.Add(message.Name, existingCode);
            _assignedOwners.Add(existingCode, message.Name);
            return opCodeField;
        }
        
        var opCodeType = _opCodeTypeHandler.GetOpCodeType(message.InterfaceType);
        ref var counter = ref _opCodeTypeHandler.GetCounterValue(message.InterfaceType);

        while (true)
        {
            if (counter > MaxIndex)
            {
                throw new InvalidOperationException($"协议类型 '{message.InterfaceType}' 的 OpCode 已超过 23 位索引上限 {MaxIndex}。");
            }

            uint code = new OpCodeIdStruct(_protocolScope, opCodeType, ++counter);
            if (_existingCodeOwners.ContainsKey(code) || _assignedOwners.ContainsKey(code))
            {
                continue;
            }
            
            opCodeField.Code = code;
            _assignedCodes.Add(message.Name, code);
            _assignedOwners.Add(code, message.Name);
            return opCodeField;
        }
    }

    public async Task SaveOpCodeCache()
    {
        if (_assignedCodes.Count == 0)
        {
            return;
        }

        var opCodeCache = new List<OpCode>();
        foreach (var kv in _assignedCodes)
        {
            opCodeCache.Add(new OpCode(kv.Key, kv.Value));
        }

        await File.WriteAllTextAsync(_opCodeCacheFile, JsonSerializer.Serialize(opCodeCache, JsonOptions),
            Encoding.UTF8);
    }
}
