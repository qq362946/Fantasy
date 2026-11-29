namespace Fantasy.ProtocolExport.Models;

public enum MessageType
{
    Message,
    Request,
    Response,
    RoamingMessage,
    RoamingRequest,
    RoamingResponse,
}

/// <summary>
/// 表示一个网络协议消息的完整定义
/// </summary>
public sealed class MessageDefinition
{
    /// <summary>
    /// 消息类名
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 实现的接口类型 (IMessage, IRequest, IResponse, IAddressMessage, etc.)
    /// </summary>
    public string InterfaceType { get; set; } = string.Empty;

    /// <summary>
    /// 所属 Scene；空字符串表示公共协议。
    /// </summary>
    public string NetworkProtocol { get; set; } = string.Empty;
    
    /// <summary>
    /// 类型消息
    /// </summary>
    public MessageType MessageType { get; set; }

    /// <summary>
    /// 响应类型 (仅适用于 Request 类型消息)
    /// </summary>
    public string? ResponseType { get; set; }

    /// <summary>
    /// RoamingType (例如:ChatRoamingType 或 MapRoamingType)
    /// </summary>
    public string? RoamingType { get; set; }

    /// <summary>
    /// 消息字段列表
    /// </summary>
    public List<FieldDefinition> Fields { get; set; } = new();

    /// <summary>
    /// OpCode 信息
    /// </summary>
    public OpCodeField? OpCode { get; set; }
    
    /// <summary>
    /// Response 类型消息的 ErrorCode 字段编号
    /// 在解析阶段自动计算，优先使用 1，如果被占用则递增查找第一个可用编号
    /// 仅对 Response/RouteTypeResponse/RoamingResponse 类型有效
    /// </summary>
    public int ErrorCodeIndex { get; set; }

    /// <summary>
    /// XML 注释文档
    /// </summary>
    public List<string> DocumentationComments { get; set; } = new();

    /// <summary>
    /// 源文件路径 (用于错误报告)
    /// </summary>
    public string SourceFile { get; set; } = string.Empty;

    /// <summary>
    /// 源文件行号 (用于错误报告)
    /// </summary>
    public int SourceLineNumber { get; set; }

    /// <summary>
    /// 是否需要 OpCode
    /// </summary>
    public bool HasOpCode => !string.IsNullOrWhiteSpace(InterfaceType);
}