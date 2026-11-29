namespace Fantasy;

/// <summary>
/// 网络运行配置。
/// </summary>
public sealed class NetworkConfig
{
    private const int DefaultMaxMessageSize = ushort.MaxValue * 16;

    /// <summary>
    /// 单条消息最大字节数，默认1048560（约1 MB）；小于等于0时使用默认值。
    /// </summary>
    public int MaxMessageSize { get; set; } = DefaultMaxMessageSize;
}
