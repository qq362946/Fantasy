using Fantasy.ConfigTable;
using Fantasy.Entitas;
using Fantasy.Network;

namespace Fantasy;

public sealed partial class Scene
{
    private ComponentRoot _componentRoot;

    /// <summary>
    /// SceneLifecycle.OnCreate 是否已经成功，成功的才在关闭时调用 OnDestroy。
    /// </summary>
    private bool _created;
    
    /// <summary>
    /// 外部网络协议
    /// </summary>
    private IServerNetwork _outerNetwork;

    /// <summary>
    /// 内部部网络协议
    /// </summary>
    private IServerNetwork _innerNetwork;
    
    /// <summary>
    /// 所在的Process
    /// </summary>
    public Process Process { get; private init; }
    
    /// <summary>
    /// 实体的PeerId
    /// </summary>
    public UInt128 PeerId { get; private set; }

    /// <summary>
    /// 和 <see cref="PeerId"/> 是同一个值，名字和 Unity 客户端实体包里的 Scene.RuntimeId 一致。
    /// </summary>
    public UInt128 RuntimeId => PeerId;
    
    /// <summary>
    /// Scene类型，对应SceneConfig的SceneType
    /// </summary>
    public string SceneType { get; private set; }
    
    /// <summary>
    /// SceneConfig的Id
    /// </summary>
    public uint SceneConfigId { get; private set; }
    
    /// <summary>
    /// 所属的世界，通过它访问数据库。Scene 的世界没有配置数据库时为 null。
    /// </summary>
    public World World { get; private set; }
    
    /// <summary>
    /// 当前Scene的上下文
    /// </summary>
    public SynchronizationContext Context { get; internal set; }
    
    /// <summary>
    /// 获取Scene对应的SceneConfig
    /// </summary>
    public SceneConfig SceneConfig => Config.Server.GetScene(SceneConfigId);
}