namespace Fantasy;

/// <summary>
/// Session 配置
/// </summary>
public sealed class SessionConfig
{
    private const int DefaultIdleTimeout = 8000;
    private const int DefaultIdleInterval = 5000;

    /// <summary>
    /// 外网连接的空闲超时时间（毫秒），超过这么久没有收到任何数据（包括心跳）就断开连接，默认8000。
    /// 小于等于0时不检测。内网服务器之间的连接不检测。
    /// </summary>
    public int IdleTimeout { get; set; } = DefaultIdleTimeout;
    
    /// <summary>
    /// 空闲检测间隔（毫秒），默认5000；小于等于0时不检测。
    /// </summary>
    public int IdleInterval { get; set; } = DefaultIdleInterval;
}