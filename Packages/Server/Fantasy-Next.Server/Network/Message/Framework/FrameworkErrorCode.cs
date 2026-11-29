namespace Fantasy;

/// <summary>
/// 定义 Fantasy 框架中的内部错误代码。
/// </summary>
public static class FrameworkErrorCode
{
    /// <summary>
    /// 表示成功的错误码
    /// </summary>
    public const uint Success = 0;
    /// <summary>
    /// 表示 Rpc 消息发送失败的错误代码。
    /// </summary>
    public const uint ErrRpcFail = 100000002; 
    /// <summary>
    /// 表示未找到 Peer 消息的错误代码。
    /// </summary>
    public const uint ErrNotFoundPeer = 100000003; 
    /// <summary>
    /// 表示 Peer 消息发送失败的错误代码。
    /// </summary>
    public const uint ErrPeerRpcFail = 100000004; 
    /// <summary>
    /// 表示漫游路由还在建立中的错误代码。
    /// </summary>
    public const uint ErrRoamingNotReady = 100000005;
    /// <summary>
    /// 表示漫游上下文、终端或调度器已关闭的错误代码。
    /// </summary>
    public const uint ErrRoamingClosed = 100000007;
    /// <summary>
    /// 表示该 roamingType 没有路由的错误代码。
    /// </summary>
    public const uint ErrRoamingNoRoute = 100000008;
    /// <summary>
    /// 表示漫游路由已经损坏（目标端的 Terminus 已关闭，或到目标 Scene 的连接断开）、需要重新 OpenRoute 的错误代码。
    /// </summary>
    public const uint ErrRoamingRouteBroken = 100000009;
    /// <summary>
    /// 表示迁移消息携带的路由版本号已过期，或者路由不在可以迁移的状态的错误代码。
    /// </summary>
    public const uint ErrRoamingVersionMismatch = 100000010;
    /// <summary>
    /// 表示传送失败的错误代码：没有等到源端的确认，或者和新 Scene 的通信出了问题。
    /// </summary>
    public const uint ErrRoamingMigrateFailed = 100000011;
}