using Fantasy.Network;
using Fantasy.Stream;

namespace Fantasy.Assembly;

/// <summary>
/// 网络协议 OpCode 解析器接口
/// </summary>
/// <remarks>
/// 此接口由 SourceGenerator 自动生成的类实现。
/// 每个包含网络协议的程序集都会生成自己的解析器实现。
/// </remarks>
public interface IOpCodeRegistrar : ISourceGenerator
{
    /// <summary>
    /// 获取所有已注册对象的TypeOpCode数组。
    /// </summary>
    /// <returns></returns>
    uint[] TypeOpCodes();

    /// <summary>
    /// 获取所有已注册对象的OpCodeType数组。
    /// </summary>
    /// <returns></returns>
    Type[] OpCodeTypes();

    /// <summary>
    /// 内网响应的反序列化委托，下标和 TypeOpCodes 一一对应；不是内网响应的协议对应位置为 null。
    /// </summary>
    Func<NetworkPackStream, IPeerResponse>[] PeerResponseDeserializes();
    
    /// <summary>
    /// 获取所有已注册对象的RoamingTypeOpCode数组。
    /// </summary>
    /// <returns></returns>
    uint[] RoamingTypeOpCodes();
        
    /// <summary>
    /// 获取所有已注册对象的RoamingType数组。
    /// </summary>
    /// <returns></returns>
    int[] RoamingTypes();
}
