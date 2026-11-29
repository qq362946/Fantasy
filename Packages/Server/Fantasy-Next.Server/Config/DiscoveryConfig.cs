using System.Text.Json.Serialization;

namespace Fantasy;

/// <summary>
/// 服务发现配置。不写这一节或 Provider 为空时只用配置表。
/// </summary>
public sealed class DiscoveryConfig
{
    private readonly Dictionary<string, string> _options = new();

    /// <summary>
    /// 用 Host.AddSceneDiscovery 注册的服务发现名字；为空时只用配置表。启动参数 --discovery 优先。
    /// </summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>
    /// 其他进程连接本进程 Scene 用的 IP；为空时用 innerBindIP。
    /// </summary>
    public string AdvertiseIP { get; init; } = string.Empty;

    /// <summary>
    /// 原样交给服务发现实现的参数，比如注册中心地址、命名空间。
    /// </summary>
    public Dictionary<string, string> Options { get => _options; init => _options = value ?? new(); }

    /// <summary>
    /// 是否打开了服务发现。
    /// </summary>
    [JsonIgnore]
    public bool Enabled => !string.IsNullOrEmpty(Provider);
}
