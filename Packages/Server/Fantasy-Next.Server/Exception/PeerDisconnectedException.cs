namespace Fantasy.Exceptions;

/// <summary>
/// 内网调用还在等待响应时，通往目标 Scene 的连接断开了。
/// </summary>
/// <remarks>
/// 连接断开后对端的响应不可能再到达，所以等待中的 Call / Send 会立刻以这个异常结束，而不是等到 RPC 超时。
/// 请求有可能已经被对端收到并执行，也可能没有，调用方需要按业务自行决定是否重试。
/// </remarks>
public sealed class PeerDisconnectedException : Exception
{
    /// <summary>
    /// 连接断开的目标 Scene 的 Id
    /// </summary>
    public uint SceneId { get; }

    public PeerDisconnectedException(uint sceneId, string message) : base(message)
    {
        SceneId = sceneId;
    }
}
