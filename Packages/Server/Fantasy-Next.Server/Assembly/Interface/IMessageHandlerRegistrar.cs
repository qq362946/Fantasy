using Fantasy.Network;
using Fantasy.Stream;
using Fantasy.Tasks;

namespace Fantasy.Assembly;

/// <summary>
/// 消息处理器解析器接口
/// 由 Source Generator 自动生成实现类，用于在程序集加载时注册网络消息处理器
/// </summary>
public interface IMessageHandlerRegistrar : ISourceGenerator
{
    /// <summary>
    /// 获取当前Scene下普通消息处理器的操作码数组
    /// </summary>
    uint[] MessageHandlerOpCodes();
    
    /// <summary>
    /// 获取当前Scene下Peer消息处理器的操作码数组
    /// </summary>
    uint[] PeerMessageHandlerOpCodes();

    /// <summary>
    /// 获取 Scene下普通消息处理器委托数组。委托自己从收到的包里反序列化出消息，再交给处理器。
    /// </summary>
    Func<Session, uint, NetworkPackStream, FTask>[] MessageHandlers();
    
    /// <summary>
    /// 获取当前Scene下Peer消息处理器委托数组。委托自己从收到的包里反序列化出消息，再交给处理器。
    /// </summary>
    Func<Session, IEntity, uint, NetworkPackStream, FTask>[] PeesMessageHandler();

    /// <summary>
    /// 获取指定 Scene 的 Peer 消息处理器在 Peer 数组中的下标。
    /// </summary>
    int[] GetPeerSceneIndices(string scene);
}