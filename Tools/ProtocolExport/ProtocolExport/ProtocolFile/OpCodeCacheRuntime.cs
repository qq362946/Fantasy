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
    // Outer 响应的 ErrorCode 字段编号：和 OpCode 一样，定下来之后每次导出都沿用，否则给响应加字段会把它挤到别的编号，新旧版本对不上。
    private readonly Dictionary<string, int> _existingErrorCodes = [];
    private readonly Dictionary<string, int> _assignedErrorCodes = [];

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

            if (opCode.ErrorCode > 0)
            {
                _existingErrorCodes.Add(opCode.Name, opCode.ErrorCode);
            }
        }
    }

    /// <summary>
    /// 固定 Outer 响应的 ErrorCode 编号：以前导出过就沿用当时的编号，否则记下这次算出来的。
    /// </summary>
    private void PinErrorCode(MessageDefinition message)
    {
        // Inner 用 MemoryPack 按声明顺序序列化，ErrorCode 固定在最前面，没有编号。
        if (_protocolScope != ProtocolScope.Outer || message.ErrorCodeIndex <= 0)
        {
            return;
        }

        if (_existingErrorCodes.TryGetValue(message.Name, out var pinned))
        {
            var clash = message.Fields.FirstOrDefault(field => string.IsNullOrEmpty(field.CustomTextLine) && field.FieldNumber == pinned);

            if (clash != null)
            {
                throw new InvalidOperationException(
                    $"消息 '{message.Name}' 的字段 '{clash.Name}'（第 {clash.SourceLineNumber} 行）使用的编号 {pinned} 已经是 ErrorCode 的编号，请给 '{clash.Name}' 换一个编号。" +
                    "ErrorCode 的编号在第一次导出时确定并记在 Outer.Cache 里，改动它会让新旧版本的客户端和服务器对不上。");
            }

            message.ErrorCodeIndex = pinned;
        }

        _assignedErrorCodes[message.Name] = message.ErrorCodeIndex;
    }

    public OpCodeField Generate(MessageDefinition message)
    {
        var opCodeField = new OpCodeField(message.Name);
        PinErrorCode(message);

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
            opCodeCache.Add(new OpCode(kv.Key, kv.Value) { ErrorCode = _assignedErrorCodes.GetValueOrDefault(kv.Key) });
        }

        await File.WriteAllTextAsync(_opCodeCacheFile, JsonSerializer.Serialize(opCodeCache, JsonOptions),
            Encoding.UTF8);
    }
}
