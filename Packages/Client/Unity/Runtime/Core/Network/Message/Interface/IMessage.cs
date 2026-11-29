using System;
// ReSharper disable CheckNamespace
namespace Fantasy.Network
{
    /// <summary>
    /// 实现了这个特性代表为网络协议
    /// </summary>
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class NetworkProtocolAttribute : System.Attribute
    {
        public NetworkProtocolAttribute() { }
    }

    /// <summary>
    /// 表示通用消息接口。
    /// </summary>
    public interface IMessage : IDisposable, IObjectPool
    {
        /// <summary>
        /// 获取消息的操作代码。
        /// </summary>
        /// <returns>操作代码。</returns>
        uint OpCode();
    
        /// <summary>
        /// 框架发送或处理完成后是否自动回收；显式 Dispose 始终清理并归还。
        /// </summary>
        bool AutoReturn { get; }
    }

    /// <summary>
    /// 表示请求消息接口。
    /// </summary>
    public interface IRequest : IMessage { }

    /// <summary>
    /// 表示响应消息接口。
    /// </summary>
    public interface IResponse : IMessage
    {
        /// <summary>
        /// 获取或设置错误代码。
        /// </summary>
        uint ErrorCode { get; set; }
    }
}
