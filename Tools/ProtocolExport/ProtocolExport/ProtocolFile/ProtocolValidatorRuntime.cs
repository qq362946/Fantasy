using Fantasy.ProtocolExport.Models;

namespace Fantasy.ProtocolExport;

public sealed class ProtocolValidatorRuntime
{
    private readonly List<string> _errors = [];
    // 名称 -> 首次定义的位置 "文件(行)"。同一个作用域的所有文件共用一个校验器，才能查出跨文件重名。
    private readonly Dictionary<string, string> _enumNames = [];
    private readonly Dictionary<string, string> _messageNames = [];

    private static readonly string[] ValidInterfaces =
    [
        "IMessage",
        "IRequest",
        "IResponse",
        "IRoamingMessage",
        "IRoamingRequest",
        "IRoamingResponse",
        "IPeerMessage",
        "IPeerRequest",
        "IPeerResponse",
        "IPeerRoamingMessage",
        "IPeerRoamingRequest",
        "IPeerRoamingResponse"
    ];

    // 漫游消息和漫游请求要写走哪种路由；漏写时生成的类缺 RoamingType 属性，编译才报错。
    private static readonly string[] RoamingInterfaces =
    [
        "IRoamingMessage",
        "IRoamingRequest",
        "IPeerRoamingMessage",
        "IPeerRoamingRequest"
    ];

    public bool HasError => _errors.Count > 0;
    
    public IReadOnlyList<string> Errors => _errors;
    
    /// <summary>
    /// 验证单个消息定义
    /// </summary>
    public bool Validate(MessageDefinition message)
    {
        var isValid = true;
        isValid &= ValidateMessageName(message, _messageNames, _enumNames, _errors);
        isValid &= ValidateInterfaceType(message, _errors);
        isValid &= ValidateResponseType(message, _errors);
        isValid &= ValidateRoamingType(message, _errors);
        isValid &= ValidateFields(message, _errors);
        return isValid;
    }
    
    /// <summary>
    /// 验证单个枚举定义
    /// </summary>
    public void Validate(EnumDefinition enumDef)
    {
        ValidateEnumName(enumDef, _enumNames, _messageNames, _errors);
        ValidateEnumValues(enumDef, _errors);
    }
    
    /// <summary>
    /// 验证消息名称唯一性
    /// </summary>
    private static bool ValidateMessageName(MessageDefinition message, Dictionary<string, string> allMessageNames, Dictionary<string, string> allEnumNames, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(message.Name))
        {
            errors.Add($"{message.SourceFile}({message.SourceLineNumber}): Message name is empty");
            return false;
        }

        if (allMessageNames.TryGetValue(message.Name, out var first))
        {
            errors.Add($"{message.SourceFile}({message.SourceLineNumber}): Duplicate message name: {message.Name} (first defined at {first})");
            return false;
        }

        // 枚举那边也会查和消息重名，这里再查一次，结果就不受文件读取顺序影响。
        if (allEnumNames.TryGetValue(message.Name, out first))
        {
            errors.Add($"{message.SourceFile}({message.SourceLineNumber}): Message name '{message.Name}' conflicts with an enum (defined at {first})");
            return false;
        }

        allMessageNames.Add(message.Name, $"{message.SourceFile}({message.SourceLineNumber})");
        
        return true;
    }
    
    /// <summary>
    /// 验证接口类型
    /// </summary>
    private static bool ValidateInterfaceType(MessageDefinition message, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(message.InterfaceType))
        {
            return true; // 没有接口类型是允许的（纯数据类）
        }

        if (!ValidInterfaces.Contains(message.InterfaceType))
        {
            errors.Add($"{message.SourceFile}({message.SourceLineNumber}): Invalid interface type '{message.InterfaceType}' for message {message.Name}");
            return false;
        }
        
        return true;
    }

    /// <summary>
    /// 验证响应类型
    /// </summary>
    private static bool ValidateResponseType(MessageDefinition message, List<string> errors)
    {
        var requestTypes = new[]
        {
            "IRequest",
            "IRoamingRequest",
            "IPeerRequest",
            "IPeerRoamingRequest"
        };

        if (requestTypes.Contains(message.InterfaceType))
        {
            if (string.IsNullOrWhiteSpace(message.ResponseType))
            {
                errors.Add($"{message.SourceFile}({message.SourceLineNumber}): Message {message.Name} is {message.InterfaceType} but missing ResponseType");
                return false;
            }
        }

        // 响应类型必须是具体的消息名，写成接口名会让源生成器生成 new IXxxResponse() 而编译失败（CS0144）
        if (ValidInterfaces.Contains(message.ResponseType))
        {
            errors.Add($"{message.SourceFile}({message.SourceLineNumber}): Message {message.Name} uses interface '{message.ResponseType}' as ResponseType, expected a response message name");
            return false;
        }

        return true;
    }

    /// <summary>
    /// 验证漫游协议写了 RoamingType
    /// </summary>
    private static bool ValidateRoamingType(MessageDefinition message, List<string> errors)
    {
        if (!RoamingInterfaces.Contains(message.InterfaceType) || !string.IsNullOrWhiteSpace(message.RoamingType))
        {
            return true;
        }

        errors.Add($"{message.SourceFile}({message.SourceLineNumber}): Message {message.Name} is {message.InterfaceType} but missing RoamingType");
        return false;
    }

    /// <summary>
    /// 验证字段定义
    /// </summary>
    private static bool ValidateFields(MessageDefinition message, List<string> errors)
    {
        var result = true;
        var fieldNames = new HashSet<string>();
        var fieldNumbers = new HashSet<int>();

        foreach (var field in message.Fields)
        {
            if (field.CustomTextLine != null) // 跳过自定义文本行
            {
                continue;
            }

            // 验证字段名唯一性
            if (!fieldNames.Add(field.Name))
            {
                result = false;
                errors.Add($"{message.SourceFile}({message.SourceLineNumber}): Duplicate field name '{field.Name}' in message {message.Name}");
            }

            // 验证字段编号唯一性
            if (!fieldNumbers.Add(field.FieldNumber))
            {
                result = false;
                errors.Add($"{message.SourceFile}({message.SourceLineNumber}): Duplicate field number {field.FieldNumber} in message {message.Name}");
            }

            // 验证字段编号范围 (ProtoBuf 要求 1-536870911)
            if (field.FieldNumber < 1 || field.FieldNumber > 536870911)
            {
                result = false;
                errors.Add($"{message.SourceFile}({message.SourceLineNumber}): Field number {field.FieldNumber} out of range (1-536870911) for field {field.Name} in message {message.Name}");
            }

            // 验证字段名称不为空
            if (string.IsNullOrWhiteSpace(field.Name))
            {
                result = false;
                errors.Add($"{message.SourceFile}({message.SourceLineNumber}): Field name is empty in message {message.Name}");
            }

            // 验证字段类型不为空
            if (string.IsNullOrWhiteSpace(field.Type))
            {
                result = false;
                errors.Add($"{message.SourceFile}({message.SourceLineNumber}): Field type is empty for field {field.Name} in message {message.Name}");
            }

            // 验证 map 字段的 key 和 value 类型
            if (field.IsMap)
            {
                result = ValidateMapField(field, message, errors);
            }
        }
        
        return result;
    }
    
    /// <summary>
    /// 验证 map 字段
    /// </summary>
    private static bool ValidateMapField(FieldDefinition field, MessageDefinition message, List<string> errors)
    {
        var result = true;
        
        // 验证 key 类型不为空
        if (string.IsNullOrWhiteSpace(field.MapKeyType))
        {
            result = false;
            errors.Add($"{message.SourceFile}({message.SourceLineNumber}): Map key type is empty for field {field.Name} in message {message.Name}");
        }

        // 验证 value 类型不为空
        if (string.IsNullOrWhiteSpace(field.MapValueType))
        {
            result = false;
            errors.Add($"{message.SourceFile}({message.SourceLineNumber}): Map value type is empty for field {field.Name} in message {message.Name}");
        }

        // 验证 map 的 key 类型必须是基本类型或枚举 (不能是复杂对象)
        var validKeyTypes = new[]
        {
            "int", "int32", "uint", "uint32", "long", "int64", "ulong", "uint64",
            "string", "bool", "byte"
        };

        var isValidKeyType = validKeyTypes.Contains(field.MapKeyType) ||
                             (!string.IsNullOrEmpty(field.MapKeyType) && char.IsUpper(field.MapKeyType[0]));

        if (!isValidKeyType && !string.IsNullOrWhiteSpace(field.MapKeyType))
        {
            result = false;
            errors.Add($"{message.SourceFile}({message.SourceLineNumber}): Invalid map key type '{field.MapKeyType}' for field {field.Name} in message {message.Name}. Key type must be a primitive type or enum");
        }
        
        return result;
    }
    
    /// <summary>
    /// 验证枚举名称唯一性
    /// </summary>
    private static void ValidateEnumName(EnumDefinition enumDef, Dictionary<string, string> allEnumNames, Dictionary<string, string> allMessageNames, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(enumDef.Name))
        {
            errors.Add($"{enumDef.SourceFilePath}({enumDef.SourceLineNumber}): Enum name is empty");
            return;
        }

        if (allEnumNames.TryGetValue(enumDef.Name, out var first))
        {
            errors.Add($"{enumDef.SourceFilePath}({enumDef.SourceLineNumber}): Duplicate enum name: {enumDef.Name} (first defined at {first})");
        }
        else
        {
            allEnumNames.Add(enumDef.Name, $"{enumDef.SourceFilePath}({enumDef.SourceLineNumber})");
        }

        // 检查枚举名称和消息名称是否冲突
        if (allMessageNames.TryGetValue(enumDef.Name, out first))
        {
            errors.Add($"{enumDef.SourceFilePath}({enumDef.SourceLineNumber}): Enum name '{enumDef.Name}' conflicts with a message (defined at {first})");
        }
    }

    /// <summary>
    /// 验证枚举值定义
    /// </summary>
    private static void ValidateEnumValues(EnumDefinition enumDef, List<string> errors)
    {
        if (enumDef.Values.Count == 0)
        {
            errors.Add($"{enumDef.SourceFilePath}({enumDef.SourceLineNumber}): Enum {enumDef.Name} has no values");
            return;
        }

        var valueNames = new HashSet<string>();
        var valueNumbers = new HashSet<int>();

        foreach (var value in enumDef.Values)
        {
            // 验证枚举值名称不为空
            if (string.IsNullOrWhiteSpace(value.Name))
            {
                errors.Add($"{enumDef.SourceFilePath}({enumDef.SourceLineNumber}):: Enum value name is empty in enum {enumDef.Name}");
                continue;
            }

            // 验证枚举值名称唯一性
            if (!valueNames.Add(value.Name))
            {
                errors.Add($"{enumDef.SourceFilePath}({enumDef.SourceLineNumber}):: Duplicate enum value name '{value.Name}' in enum {enumDef.Name}");
            }

            // 验证枚举值数字唯一性
            if (!valueNumbers.Add(value.Value))
            {
                errors.Add($"{enumDef.SourceFilePath}({enumDef.SourceLineNumber}):: Duplicate enum value {value.Value} for '{value.Name}' in enum {enumDef.Name}");
            }
        }
    }
}