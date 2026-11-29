using System.Net;
using System.Text.Json.Serialization;
using Fantasy.ConfigTable;
using Fantasy.IdFactory;
// ReSharper disable InconsistentNaming

namespace Fantasy.Discovery;

/// <summary>
/// Scene 目录里的一条记录：一个 Scene 在哪里、是什么。服务发现实现负责把注册中心里的数据转换成它。
/// </summary>
public sealed record SceneEndpoint
{
    /// <summary>
    /// SceneId，对应 SceneConfig 的 Id，范围 1 到 65535。
    /// </summary>
    public uint SceneId { get; init; }

    /// <summary>
    /// 所在的进程 Id。
    /// </summary>
    public uint ProcessId { get; init; }

    /// <summary>
    /// 所属的世界 Id。
    /// </summary>
    public uint WorldId { get; init; }

    /// <summary>
    /// Scene 类型。
    /// </summary>
    public string SceneType { get; init; } = string.Empty;

    /// <summary>
    /// 其他进程连接这个 Scene 用的内网地址，格式 ip:port，IPv6 写成 [ip]:port。
    /// </summary>
    public string InnerAddress { get; init; } = string.Empty;

    /// <summary>
    /// 外网协议：TCP、KCP、WebSocket、HTTP；不对外时为空。
    /// </summary>
    public string OuterProtocol { get; init; } = string.Empty;

    /// <summary>
    /// 客户端连接用的外网地址，格式 ip:port；不对外时为空。
    /// </summary>
    public string OuterAddress { get; init; } = string.Empty;

    /// <summary>
    /// 实例代号。同一个 SceneId 换成另一个实例（重启、迁移）时值不同，框架据此断开连向旧实例的连接。
    /// 只用配置表时为 0。
    /// </summary>
    public long Epoch { get; init; }

    /// <summary>
    /// 附加信息，原样保存，框架不解析。
    /// </summary>
    public IReadOnlyDictionary<string, string> Metadata { get; init; } = EmptyMetadata;

    /// <summary>
    /// 这个 Scene 的 PeerId，用来给它发消息：scene.PeerMessenger.Call(endpoint.PeerId, request)。
    /// </summary>
    [JsonIgnore]
    public UInt128 PeerId => new PeerIdStruct(ProcessId, SceneId);

    private static readonly IReadOnlyDictionary<string, string> EmptyMetadata = new Dictionary<string, string>();

    internal static SceneEndpoint Create(SceneConfig scene, MachineConfig machine, string innerIP, long epoch)
    {
        return new SceneEndpoint
        {
            SceneId = scene.Id,
            ProcessId = scene.ProcessConfigId,
            WorldId = scene.WorldConfigId,
            SceneType = scene.SceneType,
            InnerAddress = new IPEndPoint(IPAddress.Parse(innerIP), scene.InnerPort).ToString(),
            OuterProtocol = scene.OuterPort == 0 ? string.Empty : scene.NetworkProtocol,
            OuterAddress = scene.OuterPort == 0 ? string.Empty : new IPEndPoint(IPAddress.Parse(machine.OuterIP), scene.OuterPort).ToString(),
            Epoch = epoch
        };
    }
}
