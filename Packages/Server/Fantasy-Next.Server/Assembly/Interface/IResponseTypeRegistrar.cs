namespace Fantasy.Assembly;

/// <summary>
/// 网络协议响应类型注册器接口
/// 用于根据 OpCode 解析对应的响应消息类型
/// 此接口通常由 NetworkProtocolGenerator 自动生成实现
/// </summary>
public interface IResponseTypeRegistrar : ISourceGenerator
{
    /// <summary>
    /// OpCodes
    /// </summary>
    /// <returns></returns>
    uint[] OpCodes();

    /// <summary>
    /// Types
    /// </summary>
    /// <returns></returns>
    Type[] Types();

    /// <summary>
    /// 按请求 OpCode 的相同下标获取工厂，支持对象池的响应通过 Create() 租借。
    /// </summary>
    Func<Network.IResponse>[] ResponseFactories();
}
