// ReSharper disable CheckNamespace
namespace Fantasy.Network;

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

/// <summary>
/// 内网消息的接口，继承自请求接口。
/// </summary>
public interface IPeerMessage : IMessage { }

/// <summary>
/// 内网消息请求接口，继承自普通内网消息接口。
/// </summary>
public interface IPeerRequest : IPeerMessage { }

/// <summary>
/// 内网消息响应接口，继承自响应接口。
/// </summary>
public interface IPeerResponse : IPeerMessage, IResponse { }

/// <summary>
/// 表示漫游协议的消息接口。
/// </summary>
public interface IRoamingMessage : IPeerMessage
{
    /// <summary>
    /// 这条协议走哪一条漫游路由。
    /// </summary>
    int RoamingType { get; }
}

/// <summary>
/// 漫游协议的请求接口。
/// </summary>
public interface IRoamingRequest : IRoamingMessage { }

/// <summary>
/// 漫游协议的响应接口。
/// </summary>
public interface IRoamingResponse : IPeerResponse { }

/// <summary>
/// 服务器内部的漫游消息接口：由 Gate 或另一个 Terminus 发往 Terminus。
/// </summary>
public interface IPeerRoamingMessage : IRoamingMessage { }

/// <summary>
/// 服务器内部的漫游请求接口。
/// </summary>
public interface IPeerRoamingRequest : IPeerRoamingMessage, IRoamingRequest { }

/// <summary>
/// 服务器内部的漫游响应接口。
/// </summary>
public interface IPeerRoamingResponse : IRoamingResponse { }