using Fantasy.ConfigTable;
using Fantasy.Entitas;
using Fantasy.IdFactory;
using Fantasy.Network;
using Fantasy.Network.KCP;
using Fantasy.Network.TCP;
using Fantasy.Roaming;
using Fantasy.Serialize;
using Fantasy.Tasks;
// ReSharper disable AsyncVoidLambda

namespace Fantasy;

/// <summary>
/// 表示一个场景
/// </summary>
public sealed partial class Scene : IComponentHost
{
    ComponentRoot IComponentHost.GetComponentRoot(bool create) => ComponentRoot.Get(ref _componentRoot, this, this, create);

    /// <summary>
    /// ProtoBuf序列化器
    /// </summary>
    public ProtoBufSerialize ProtoBufSerialize { get; private set; }
    
    /// <summary>
    /// 消息分发器
    /// </summary>
    internal MessageDispatcher MessageDispatcher { get; private set; }
    
    /// <summary>
    /// 时间任务调度器
    /// </summary>
    public TimerScheduler TimerScheduler { get; private set; }
    
    /// <summary>
    /// 协程锁调度器
    /// </summary>
    public CoroutineLockScheduler CoroutineLockScheduler { get; private set; }

    /// <summary>
    /// 事件调度器
    /// </summary>
    public EventScheduler EventScheduler { get; private set; }

    /// <summary>
    /// 实体系统调度器
    /// </summary>
    public EntitySystemScheduler EntitySystemScheduler { get; private set; }
    
    /// <summary>
    /// Scene 消息助手
    /// </summary>
    public PeerMessenger PeerMessenger { get; private set; }

    /// <summary>
    /// EventAwaiterScheduler
    /// </summary>
    public EventAwaiterScheduler AwaiterScheduler { get; private set; }

    /// <summary>
    /// 漫游调度器（源端）
    /// </summary>
    public RoamingScheduler RoamingScheduler { get; private set; }

    /// <summary>
    /// 漫游终端调度器（目标端）
    /// </summary>
    public TerminusScheduler TerminusScheduler { get; private set; }
    
    /// <summary>
    /// Scene 上线、下线通知（SceneDiscoveryLifecycle）的调度器
    /// </summary>
    private Discovery.SceneDiscoveryScheduler DiscoveryScheduler { get; set; }

    /// <summary>
    /// 创建一个Scene
    /// </summary>
    /// <param name="process">所属的Process</param>
    /// <param name="machineConfig">对应的MachineConfig配置文件</param>
    /// <param name="sceneConfig">对应的SceneConfig配置文件</param>
    /// <returns>创建成功后会返回创建的Scene的实例</returns>
    internal static async FTask CreateAsync(Process process, MachineConfig machineConfig, SceneConfig sceneConfig)
    {
        var sceneConfigId = sceneConfig.Id;
        var worldConfigId = sceneConfig.WorldConfigId;

        var scene = new Scene
        {
            Process = process,
            SceneType = sceneConfig.SceneType,
            SceneConfigId = sceneConfigId,
            EntityIdFactory = new EntityIdFactory(sceneConfigId),
            PeerIdFactory = new PeerIdFactory(process.Id, sceneConfigId),
            PeerId = new PeerIdStruct(process.Id, sceneConfigId)
        };
        
        SynchronizationContext.Run(async () =>
        {
            scene.Context = (SynchronizationContext)System.Threading.SynchronizationContext.Current;
            
            // 初始化 Scene 消息助手
            scene.PeerMessenger = new PeerMessenger(scene);
            // 初始化 时间任务 调度器
            scene.TimerScheduler = new TimerScheduler(scene);
            // 初始化 protobuf 序列化器
            scene.ProtoBufSerialize = await new ProtoBufSerialize().Initialize(scene);
            // 初始化 网络消息分发器
            scene.MessageDispatcher = await new MessageDispatcher().Initialize(scene);
            // 初始化 事件调度器
            scene.EventScheduler = await new EventScheduler().Initialize(scene);
            // 初始化 实体生命周期系统 调度器
            scene.EntitySystemScheduler = await new EntitySystemScheduler().Initialize(scene);
            // 初始化 协程锁 调度器
            scene.CoroutineLockScheduler = new CoroutineLockScheduler(scene);
            // 初始化 所属的世界和它的数据库（数据库要用协程锁）
            scene.World = World.Create(scene, worldConfigId);
            // 初始化 EventAwaiterScheduler
            scene.AwaiterScheduler = new EventAwaiterScheduler(scene);
            // 初始化 漫游调度器
            scene.RoamingScheduler = await new RoamingScheduler(scene).Initialize();
            // 初始化 Scene 上线、下线通知
            scene.DiscoveryScheduler = await new Discovery.SceneDiscoveryScheduler(scene).Initialize();
            // 初始化 漫游终端调度器
            scene.TerminusScheduler = await new TerminusScheduler(scene).Initialize();
        });
        
        Scene_ThreadScheduler.Add(scene);

        // 先登记到 Process：后面的业务初始化或者监听失败时，Process 关闭会把这个 Scene 一起关掉。
        process.AddScene(scene);
        scene.AddEntity(scene);

        // 业务层的初始化，在 Scene 自己的线程上执行并等它完成；完成之前不监听网络、不加入目录，收不到外面的消息。
        await RunOnScene(scene, () => SceneLifecycle.Find(scene).OnCreate(scene));
        scene._created = true;
        
        // 设置 Scene 的外部网络
        if (sceneConfig.OuterPort != 0)
        {
            switch (sceneConfig.NetworkProtocol)
            {
                case "TCP":
                {
                    var outerNetwork = new TCPServerNetwork(scene, scene.Context, NetworkTarget.Outer);
                    outerNetwork.Listen($"{machineConfig.OuterBindIP}:{sceneConfig.OuterPort}");
                    scene._outerNetwork = outerNetwork;
                    break;
                }
                case "KCP":
                {
                    var outerNetwork = new KCPServerNetwork(scene, scene.Context);
                    outerNetwork.Listen($"{machineConfig.OuterBindIP}:{sceneConfig.OuterPort}");
                    scene._outerNetwork = outerNetwork;
                    break;
                }
                case "WebSocket":
                {
                    var outerNetwork = new Network.WebSocket.WebSocketServerNetwork(scene, scene.Context);
                    outerNetwork.Listen($"{machineConfig.OuterBindIP}:{sceneConfig.OuterPort}");
                    scene._outerNetwork = outerNetwork;
                    break;
                }
                case "HTTP":
                {
                    var outerNetwork = new Network.HTTP.HTTPServerNetwork(scene, scene.Context);
                    outerNetwork.Listen($"{machineConfig.OuterBindIP}:{sceneConfig.OuterPort}");
                    scene._outerNetwork = outerNetwork;
                    break;
                }
                default:
                {
                    throw new NotImplementedException($"Network protocol '{sceneConfig.NetworkProtocol}' is not implemented.");
                }
            }
        }

        // 设置 Scene 的内部（对等）网络
        if (sceneConfig.InnerPort != 0)
        {
            var outerNetwork = new TCPServerNetwork(scene, scene.Context, NetworkTarget.Inner);
            outerNetwork.Listen($"{machineConfig.InnerBindIP}:{sceneConfig.InnerPort}");
            scene._innerNetwork = outerNetwork;
        }
        
        // 已经在监听：加入目录，并把目录里已有的 Scene 补发给它。
        Discovery.SceneDirectory.OnSceneStarted(scene, Host.LocalEndpoint(sceneConfig, machineConfig));
    }

    /// <summary>
    /// 在 Scene 自己的线程上执行一个异步方法，等它完成；异常原样抛给调用方。
    /// </summary>
    private static Task RunOnScene(Scene scene, Func<FTask> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        scene.Context.Post(async () =>
        {
            try
            {
                await action();
                completion.SetResult();
            }
            catch (Exception e)
            {
                completion.SetException(e);
            }
        });

        return completion.Task;
    }

    internal void Update()
    {
        // 每一步都可能接着把 Scene 关掉：比如 SceneLifecycle.OnDestroy 里等的定时器在这里到期，关闭流程的剩余部分就在这一步里同步执行完了。
        TimerScheduler.Update();

        if (IsDisposed)
        {
            return;
        }

        EntitySystemScheduler.Update();

        if (IsDisposed)
        {
            return;
        }

        PeerMessenger.CheckTimeouts(Environment.TickCount64);
    }
}
