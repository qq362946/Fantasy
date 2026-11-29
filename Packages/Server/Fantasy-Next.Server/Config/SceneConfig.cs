using System.Runtime.Serialization;
using System.Text.Json.Serialization;
using Fantasy.IdFactory;

namespace Fantasy.ConfigTable;

/// <summary>
/// Scene配置。
/// </summary>
public sealed class SceneConfig: IJsonOnDeserialized
{
    /// <summary>
    /// ID
    /// </summary>
    public uint Id { get; init; }
    
    /// <summary>
    /// 进程Id
    /// </summary>
    public uint ProcessConfigId { get; init; }
    
    /// <summary>
    /// 世界Id
    /// </summary>
    public uint WorldConfigId { get; init; }
    
    /// <summary>
    /// Scene类型
    /// </summary>
    public string SceneType { get; init; } = string.Empty;

    /// <summary>
    /// 协议类型
    /// TCP、KCP、WebSocket、HTTP；无外网时为空字符串。
    /// </summary>
    public string NetworkProtocol { get; init; } = string.Empty;

    /// <summary>
    /// 外网监听端口，0表示不对外开放。
    /// </summary>
    public int OuterPort { get; init; } = 0;
    
    /// <summary>
    /// 内网端口
    /// </summary>
    public int InnerPort { get; init; }
    
    /// <summary>
    /// PeerId
    /// </summary>
    [JsonIgnore] 
    [IgnoreDataMember]
    public UInt128 PeerId { get; private set; }

    public void OnDeserialized()
    {
        PeerId = new PeerIdStruct(ProcessConfigId, Id);
    }
}
