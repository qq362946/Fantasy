using System;
using Fantasy.Stream;
using Fantasy.Tasks;

namespace Fantasy.Assembly
{
    /// <summary>
    /// 消息处理器解析器接口
    /// 由 Source Generator 自动生成实现类，用于在程序集加载时注册网络消息处理器
    /// </summary>
    public interface IMessageHandlerRegistrar : ISourceGenerator
    {
        /// <summary>
        /// 获取所有消息处理器的操作码数组
        /// </summary>
        uint[] MessageHandlerOpCodes();

        /// <summary>
        /// 获取所有消息处理器委托数组。委托自己从收到的包里反序列化出消息，再交给处理器。
        /// </summary>
        Func<Session, uint, NetworkPackStream, FTask>[] MessageHandlers();
    }
}
