using System.Text.RegularExpressions;
using Fantasy.ProtocolExport.Models;
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider adding the 'required' modifier or declaring as nullable.
#pragma warning disable CS8625 // Cannot convert null literal to non-nullable reference type.

namespace Fantasy.ProtocolExport;

/// <summary>
/// 解析结果
/// </summary>
public readonly struct ParseResult
{
    public string NetworkProtocol { get; }
    public List<EnumDefinition> Enums { get; } = new();
    public Dictionary<string, MessageDefinition> Messages { get; init; } = new();

    public ParseResult(string networkProtocol, Dictionary<string, MessageDefinition> messages, List<EnumDefinition> enums)
    {
        NetworkProtocol = networkProtocol;
        Messages = messages;
        Enums = enums;
    }
}

/// <summary>
/// 解析器状态
/// </summary>
public enum ParserState
{
    /// <summary>
    /// 等待 message/enum 声明
    /// </summary>
    WaitingForMessage,

    /// <summary>
    /// 解析 message 头部（等待左大括号）
    /// </summary>
    ParsingMessageHeader,

    /// <summary>
    /// 解析字段
    /// </summary>
    ParsingFields,

    /// <summary>
    /// 解析 enum 头部（等待左大括号）
    /// </summary>
    ParsingEnumHeader,

    /// <summary>
    /// 解析枚举值
    /// </summary>
    ParsingEnumValues
}

public sealed partial class ProtocolFileRuntime
{
    private string _sourceFile;

    private int _currentEnumValue = 0;
    private EnumDefinition? _currentEnum;
    private MessageDefinition? _currentMessage;
    private ParserState _state = ParserState.WaitingForMessage;
    
    private readonly List<string> _pendingComments = new();
    
    /// <summary>
    /// 字段解析正则表达式: type name = number, 支持中日韩等非英文字符, 支持C#的可空符号:?
    /// </summary>
    [GeneratedRegex(@"^\s*([\p{L}_][\p{L}\p{N}_]*\??)\s+([\p{L}_][\p{L}\p{N}_]*)\s*=\s*(\d+)\s*;$")]
    private static partial Regex FieldRegex();
    
    /// <summary>
    /// Map 字段名称和编号解析正则表达式: name = number, 支持中日韩等非英文字符, 支持C#的可空符号:?
    /// </summary>
    [GeneratedRegex(@"^\s*([\p{L}_][\p{L}\p{N}_]*\??)\s*=\s*(\d+)\s*;$")]
    private static partial Regex MapFieldRegex();
    
    /// <summary>
    /// 枚举值解析正则表达式: Name = Value 或 Name, 支持中日韩等非英文字符, 支持C#的可空符号:?
    /// </summary>
    [GeneratedRegex(@"^\s*([\p{L}_][\p{L}\p{N}_]*\??)(?:\s*=\s*(\d+))?\s*$")]
    private static partial Regex EnumValueRegex();

    [GeneratedRegex(@"^option\s*\(\s*NetworkProtocol\b")]
    private static partial Regex NetworkProtocolOptionPrefixRegex();

    [GeneratedRegex(@"^option\s*\(\s*NetworkProtocol\s*\)\s*=\s*""([^""]*)""\s*;\s*(?://.*)?$")]
    private static partial Regex NetworkProtocolRegex();
    
    /// <summary>
    /// 判断是否为 Response 类型
    /// </summary>
    private static bool IsResponseType(MessageType type) => type is MessageType.Response or MessageType.RoamingResponse;
    
    public bool TryParse(string sourceFile, out ParseResult result)
    {
        _sourceFile = sourceFile;
        var lines = File.ReadAllLines(sourceFile);

        if (lines.Length == 0)
        {
            result = default;
            return false;
        }
        
        var networkProtocol = string.Empty;
        var enums = new List<EnumDefinition>();
        var messages = new Dictionary<string, MessageDefinition>();

        for (var i = 0; i < lines.Length; i++)
        {
            var lineNumber = i + 1;
            var line = lines[i].Trim();
            
            // 跳过空行
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            
            // 处理协议的归属
            if (_state == ParserState.WaitingForMessage && NetworkProtocolOptionPrefixRegex().IsMatch(line))
            {
                var match = NetworkProtocolRegex().Match(line);
                if (!match.Success)
                {
                    throw new FormatException($"{_sourceFile}({lineNumber}): Invalid NetworkProtocol declaration format: {line}");
                }

                networkProtocol = match.Groups[1].Value;
                continue;
            }
            
            // 处理 XML 注释 (///) - 会参与代码生成
            if (line.StartsWith("///"))
            {
                _pendingComments.Add(line.Substring(3).Trim());
                continue;
            }
            
            // 处理普通注释 (//) - 仅在 .proto 文件中显示，不参与代码生成
            if (line.StartsWith("//"))
            {
                // 跳过普通注释，不加入 _pendingComments
                continue;
            }

            // 处理 message 声明
            if (line.StartsWith("message"))
            {
                EnsureClosed(lineNumber);
                ParseMessageDeclaration(line, lineNumber);
                continue;
            }
            
            // 处理 enum 声明
            if (line.StartsWith("enum"))
            {
                EnsureClosed(lineNumber);
                ParseEnumDeclaration(line, lineNumber);
                continue;
            }
            
            switch (_state)
            {
                case ParserState.ParsingEnumHeader:
                {
                    // 处理枚举头部
                    EnsureOpenBrace(line, lineNumber);
                    _state = ParserState.ParsingEnumValues;
                    continue;
                }
                case ParserState.ParsingEnumValues:
                {
                    // 处理枚举值
                    if (line == "}")
                    {
                        // 枚举解析完成
                        if (_currentEnum != null)
                        {
                            enums.Add(_currentEnum );
                            _currentEnum = null;
                        }

                        _state = ParserState.WaitingForMessage;
                        continue;
                    }

                    // 解析枚举值
                    ParseEnumValue(line, lineNumber);
                    continue;
                }
                case ParserState.ParsingMessageHeader:
                {
                    // 处理消息体
                    EnsureOpenBrace(line, lineNumber);
                    _state = ParserState.ParsingFields;
                    continue;
                }
                case ParserState.ParsingFields:
                {
                    if (line == "}")
                    {
                        // 消息解析完成
                        if (_currentMessage != null)
                        {
                            var message = _currentMessage;
                            // 如果是 Response 类型，计算 ErrorCode 的可用编号
                            if (IsResponseType(message.MessageType))
                            {
                                message.ErrorCodeIndex = CalculateErrorCodeIndex(message);
                            }
                        
                            // 同一个文件里重名：字典自己抛的异常不带文件和行号，这里按校验器的格式报。
                            if (messages.TryGetValue(message.Name, out var first))
                            {
                                throw new FormatException($"{_sourceFile}({message.SourceLineNumber}): Duplicate message name: {message.Name} (first defined at {first.SourceFile}({first.SourceLineNumber}))");
                            }

                            messages.Add(message.Name, message);
                            _currentMessage = null;
                        }
                    
                        _state = ParserState.WaitingForMessage;
                        continue;
                    }
                
                    // 解析字段
                    ParseField(line, lineNumber);
                    continue;
                }
            }
        }
        
        // 最后一个消息或枚举漏写了右括号。
        EnsureClosed(lines.Length);

        result = new ParseResult(networkProtocol, messages, enums);
        return true;
    }

    /// <summary>
    /// 开始新的消息或枚举（以及文件结束）之前，上一个必须已经用 '}' 结束；否则它会被悄悄丢掉，导出还显示成功。
    /// </summary>
    private void EnsureClosed(int lineNumber)
    {
        if (_state == ParserState.WaitingForMessage)
        {
            return;
        }

        var (kind, name, start) = _currentMessage != null
            ? ("消息", _currentMessage.Name, _currentMessage.SourceLineNumber)
            : ("枚举", _currentEnum?.Name, _currentEnum?.SourceLineNumber ?? 0);

        throw new FormatException($"{_sourceFile}({lineNumber}): 上一个{kind} '{name}'（第 {start} 行）没有结束，缺少 '}}'。消息和枚举不能嵌套。");
    }

    /// <summary>
    /// 声明的下一行必须是单独一行的 '{'，后面可以跟 // 注释。其他内容以前会被跳过，整个消息随之丢失。
    /// </summary>
    private void EnsureOpenBrace(string line, int lineNumber)
    {
        if (line == "{" || (line.StartsWith('{') && line[1..].TrimStart().StartsWith("//")))
        {
            return;
        }

        var name = _currentMessage?.Name ?? _currentEnum?.Name;
        throw new FormatException($"{_sourceFile}({lineNumber}): '{name}' 的声明后面应该是单独一行的 '{{'，实际是: {line}");
    }
    
    private void ParseMessageDeclaration(string line, int lineNumber)
    {
        var parts = line.Split(["//"], StringSplitOptions.None);
        var messagePart = parts[0].Trim();
        var messageName = messagePart.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)[1];
        
        var message = new MessageDefinition
        {
            Name = messageName,
            SourceFile = _sourceFile,
            SourceLineNumber = lineNumber,
            DocumentationComments = new List<string>(_pendingComments)
        };
        
        _pendingComments.Clear();

        try
        {
            // 解析接口类型和参数 (// IRequest,G2C_Login,MapRoamingType)
            if (parts.Length > 1)
            {
                var parameters = parts[1].Trim()
                    .Split([','], StringSplitOptions.RemoveEmptyEntries)
                    .Select(p => p.Trim())
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .ToArray();

                if (parameters.Length <= 0)
                {
                    return;
                }

                message.InterfaceType = parameters[0];

                switch (parameters.Length)
                {
                    case 1:
                    {
                        if (message.InterfaceType.Contains("IResponse") ||
                            message.InterfaceType.Contains("IPeerResponse"))
                        {
                            message.MessageType = MessageType.Response;
                        }
                        else if (message.InterfaceType.Contains("IRoamingResponse") ||
                                 message.InterfaceType.Contains("IPeerRoamingResponse"))
                        {
                            message.MessageType = MessageType.RoamingResponse;
                        }
                        else if (message.InterfaceType.Contains("IMessage"))
                        {
                            message.MessageType = MessageType.Message;
                        }

                        break;
                    }
                    case 2:
                    {
                        var secondParam = parameters[1];

                        if (message.InterfaceType.Contains("IRoamingMessage") ||
                            message.InterfaceType.Contains("IPeerRoamingMessage"))
                        {
                            message.MessageType = MessageType.RoamingMessage;
                            message.RoamingType = $"Fantasy.RoamingType.{secondParam}";
                        }
                        else if (message.InterfaceType.Contains("IRoamingRequest") ||
                                 message.InterfaceType.Contains("IPeerRoamingRequest"))
                        {
                            // 漫游请求少写了 RoamingType：先记下响应名，校验时只报缺的 RoamingType。
                            message.MessageType = MessageType.RoamingRequest;
                            message.ResponseType = secondParam;
                        }
                        else if (message.InterfaceType.Contains("IRequest") ||
                                 message.InterfaceType.Contains("IPeerMessage") ||
                                 message.InterfaceType.Contains("IPeerRequest"))
                        {
                            message.MessageType = MessageType.Request;
                            message.ResponseType = secondParam;
                        }

                        break;
                    }
                    case 3:
                    {
                        var secondParam = parameters[1];
                        var thirdParam = parameters[2];

                        if (message.InterfaceType.Contains("IRoamingRequest") ||
                            message.InterfaceType.Contains("IPeerRoamingRequest"))
                        {
                            message.MessageType = MessageType.RoamingRequest;
                            message.ResponseType = secondParam;
                            message.RoamingType = $"Fantasy.RoamingType.{thirdParam}";
                        }

                        break;
                    }
                }
            }
        }
        finally
        {
            _currentMessage = message;
            _state = ParserState.ParsingMessageHeader;
        }
    }
    
    private void ParseEnumDeclaration(string line, int lineNumber)
    {
        // 格式: enum EnumName
        var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        
        if (parts.Length < 2)
        {
            throw new FormatException($"{_sourceFile}({lineNumber}): Invalid enum declaration format: {line}");
        }
        
        var enumName = parts[1];

        var enumDef = new EnumDefinition
        {
            Name = enumName,
            SourceFilePath = _sourceFile,
            SourceLineNumber = lineNumber,
            DocumentationComments = new List<string>(_pendingComments)
        };

        _pendingComments.Clear();
        _currentEnum = enumDef;
        _state = ParserState.ParsingEnumHeader;
        _currentEnumValue = 0;
    }
    
    /// <summary>
    /// 解析枚举值定义 (Success = 0 或 Error = 1,)
    /// </summary>
    private void ParseEnumValue(string line, int lineNumber)
    {
        if (_currentEnum == null)
        {
            return;
        }

        // 提取行尾的 /// 注释
        var commentIndex = line.IndexOf("///", StringComparison.Ordinal);

        if (commentIndex > 0)
        {
            var inlineComment = line.Substring(commentIndex + 3).Trim();
            if (!string.IsNullOrWhiteSpace(inlineComment))
            {
                _pendingComments.Add(inlineComment);
            }
            line = line.Substring(0, commentIndex).Trim();
        }
        else
        {
            // 移除普通的行尾注释 (// xxx)
            commentIndex = line.IndexOf("//", StringComparison.Ordinal);
            if (commentIndex > 0)
            {
                line = line.Substring(0, commentIndex).Trim();
            }
        }

        // 移除末尾的 Protobuf 分号或原有逗号
        line = line.TrimEnd(';', ',').Trim();

        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        // 解析枚举值: Name = Value 或 Name
        var match = EnumValueRegex().Match(line);

        if (match.Success)
        {
            var valueName = match.Groups[1].Value;
            var hasExplicitValue = !string.IsNullOrWhiteSpace(match.Groups[2].Value);
            var valueNumber = hasExplicitValue ? int.Parse(match.Groups[2].Value) : _currentEnumValue;

            var enumValue = new EnumValueDefinition
            {
                Name = valueName,
                Value = valueNumber,
                SourceLineNumber = lineNumber,
                DocumentationComments = new List<string>(_pendingComments)
            };

            _currentEnum.Values.Add(enumValue);
            _currentEnumValue = valueNumber + 1;
            _pendingComments.Clear();
        }
        else
        {
            throw new FormatException($"{_sourceFile}({lineNumber}): Invalid enum value format: {line}");
        }
    }
    
    /// <summary>
    /// 解析字段定义
    /// </summary>
    private void ParseField(string line, int lineNumber)
    {
        if (_currentMessage == null)
        {
            return;
        }
        
        // 优先解析自定义文本行
        var customText = TryParseCustomTextLineOnField(line);
        if (customText != null)
        {
            EndField(customText);
            return;
        }
        
        // 提取行尾的 /// 注释
        var commentIndex = line.IndexOf("///", StringComparison.Ordinal);

        if (commentIndex > 0)
        {
            var inlineComment = line.Substring(commentIndex + 3).Trim();
            
            if (!string.IsNullOrWhiteSpace(inlineComment))
            {
                _pendingComments.Add(inlineComment);
            }
            
            line = line.Substring(0, commentIndex).Trim();
        }
        else
        {
            // 移除普通的行尾注释 (// xxx)
            commentIndex = line.IndexOf("//", StringComparison.Ordinal);
            if (commentIndex > 0)
            {
                line = line.Substring(0, commentIndex).Trim();
            }
        }
        
        FieldDefinition? field = null;
        
        if (line.StartsWith("map"))
        {
            field = ParseMapField(line, lineNumber);
        }
        else if (line.StartsWith("repeatedArray"))
        {
            field = ParseRepeatedField(line, lineNumber, FieldCollectionType.RepeatedArray, "repeatedArray");
        }
        else if (line.StartsWith("repeatedList"))
        {
            field = ParseRepeatedField(line, lineNumber, FieldCollectionType.RepeatedList, "repeatedList");
        }
        else if (line.StartsWith("repeated"))
        {
            field = ParseRepeatedField(line, lineNumber, FieldCollectionType.Repeated, "repeated");
        }
        else if (line.StartsWith("bytes"))
        {
            field = ParseBytesField(line, lineNumber);
        }
        else
        {
            field = ParseRegularField(line, lineNumber);
        }
        
        EndField(field, new List<string>(_pendingComments));
        
        void EndField(FieldDefinition fieldDefinition, List<string> documentationComments = null)
        {
            fieldDefinition.KeyIndex = fieldDefinition.FieldNumber;
            fieldDefinition.DocumentationComments = documentationComments;
            _currentMessage.Fields.Add(fieldDefinition);
            _pendingComments.Clear();
        }
    }
    
    /// <summary>
    /// 解析 map 字段：<c>map&lt;keyType, valueType&gt; name = number</c>
    /// </summary>
    private FieldDefinition ParseMapField(string line, int lineNumber)
    {
        // 格式: map<int32, string> Dic = 3;
        // 移除 "map" 前缀
        var content = line.Substring(3).Trim();

        // 提取 <keyType, valueType>
        var genericStart = content.IndexOf('<');
        var genericEnd = content.IndexOf('>');

        if (genericStart == -1 || genericEnd == -1 || genericEnd <= genericStart)
        {
            throw new FormatException($"{_sourceFile}({lineNumber}): Invalid map format, expected 'map<keyType, valueType> name = number': {line}");
        }

        var genericContent = content.Substring(genericStart + 1, genericEnd - genericStart - 1).Trim();
        var types = genericContent.Split(',');

        if (types.Length != 2)
        {
            throw new FormatException($"{_sourceFile}({lineNumber}): Map must have exactly 2 type parameters (key, value): {line}");
        }

        var keyType = types[0].Trim();
        var valueType = types[1].Trim();

        // 提取字段名和编号: name = number;
        // 注意：这里剩余部分是 "Dic = 3;" 格式（没有类型名）
        var remaining = content.Substring(genericEnd + 1).Trim();
        var match = MapFieldRegex().Match(remaining);

        if (!match.Success)
        {
            throw new FormatException($"{_sourceFile}({lineNumber}) Invalid map field format after type parameters, expected 'name = number;': {line}");
        }

        return new FieldDefinition
        {
            Type = $"Dictionary<{keyType}, {valueType}>",       // 存储为完整类型以便后续处理
            Name = match.Groups[1].Value,                       // 第一个捕获组是字段名
            FieldNumber = int.Parse(match.Groups[2].Value),     // 第二个捕获组是字段编号
            CollectionType = FieldCollectionType.Map,
            MapKeyType = keyType,
            MapValueType = valueType,
            SourceLineNumber = lineNumber
        };
    }
    
    /// <summary>
    /// 解析重复字段 (repeated/repeatedArray/repeatedList type name = number)
    /// </summary>
    private FieldDefinition ParseRepeatedField(string line, int lineNumber, FieldCollectionType collectionType, string keyword)
    {
        // 格式: repeated int Items = 1
        var content = line.Substring(keyword.Length).Trim();
        var match = FieldRegex().Match(content);

        if (!match.Success)
        {
            throw new FormatException($"{_sourceFile}({lineNumber}): Invalid repeated field format: {line}");
        }

        return new FieldDefinition
        {
            Type = match.Groups[1].Value,
            Name = match.Groups[2].Value,
            FieldNumber = int.Parse(match.Groups[3].Value),
            CollectionType = collectionType,
            SourceLineNumber = lineNumber
        };
    }
    
    /// <summary>
    /// 解析 bytes 字段 (bytes name = number)
    /// </summary>
    /// <returns></returns>
    private FieldDefinition ParseBytesField(string line, int lineNumber)
    {
        // 格式: bytes Data = 1;
        // var content = line.Substring("bytes".Length).Trim();
        var match = FieldRegex().Match(line);

        if (!match.Success)
        {
            throw new FormatException($"{_sourceFile}({lineNumber}): Invalid bytes field format: {line}");
        }

        // bytes 本质上是 byte 的数组
        return new FieldDefinition
        {
            Type = "byte",                                          // bytes → byte
            Name = match.Groups[2].Value,                           // 但这里匹配的是 name，不是 type！
            FieldNumber = int.Parse(match.Groups[3].Value),
            CollectionType = FieldCollectionType.Bytes,
            SourceLineNumber = lineNumber
        };
    }
    
    /// <summary>
    /// 解析普通字段 (type name = number)
    /// </summary>
    private FieldDefinition ParseRegularField(string line, int lineNumber)
    {
        // 格式: string Account = 1
        var match = FieldRegex().Match(line);

        if (!match.Success)
        {
            throw new FormatException($"{_sourceFile}({lineNumber}): Invalid field format: {line}");
        }

        return new FieldDefinition
        {
            Type = match.Groups[1].Value,
            Name = match.Groups[2].Value,
            FieldNumber = int.Parse(match.Groups[3].Value),
            CollectionType = FieldCollectionType.Normal,
            SourceLineNumber = lineNumber
        };
    }
    
    private static FieldDefinition? TryParseCustomTextLineOnField(string line)
    {
        var span = line.AsSpan();
        
        if (!span.StartsWith("#"))
        {
            return null;
        }
        
        span = span.Slice(1);
        var result = span.ToString();

        return new FieldDefinition
        {
            CustomTextLine = result
        };
    }
    
    /// <summary>
    /// 计算 Response 类型消息的 ErrorCode 字段编号
    /// 优先使用 1，如果被占用则递增查找第一个可用编号
    /// </summary>
    private static int CalculateErrorCodeIndex(MessageDefinition message)
    {
        // 收集所有已使用的字段编号
        var usedNumbers = new HashSet<int>();
        foreach (var field in message.Fields)
        {
            // 跳过自定义文本行
            if (!string.IsNullOrEmpty(field.CustomTextLine))
            {
                continue;
            }
            usedNumbers.Add(field.FieldNumber);
        }
    
        // 从 1 开始查找第一个可用的编号
        var candidate = 1;
        while (usedNumbers.Contains(candidate))
        {
            candidate++;
        }
    
        return candidate;
    }
}
