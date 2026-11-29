# Scene 与生命周期

Scene 是服务器上承载业务的基本单位，Gate、Map、Chat 这些角色都是 Scene。本文讲 Scene 的线程模型、常用成员，以及怎么用 `SceneLifecycle` 在 Scene 创建和关闭时执行自己的代码。

## 1. Scene 从配置来

Scene 写在 `Fantasy.jsonc` 的 `machines → processes → scenes` 里，启动时由框架按配置创建，字段说明见 [Fantasy.jsonc 配置详解](01-Configuration.md)。

- `type` 是 Scene 类型，同一类型可以有多个实例（默认配置里就有两个 Map）。消息处理器、事件、`SceneLifecycle` 都按类型绑定。
- `id` 会编进实体的 Id 里，上线后不要改。
- 启动哪些 Scene 由运行模式决定，见 [命令行参数与部署](02-CommandLine.md#2-启动哪些进程)。
- Scene 列表固定在配置里，运行时不能新增或删除。`Scene.Dispose()` 会直接抛 `NotSupportedException`，Scene 的生命周期完全由框架管理。

> **注意**：Develop 模式下多个进程跑在同一个系统进程里，但每个 `Process` 仍然互相独立。只有**同一个 `Process`** 里的 Scene 之间走本地直投，不同 `Process` 之间仍走内网 TCP。

## 2. 线程模型

每个 Scene 有一条自己的线程，线程名是 `Fantasy.Scene.{PeerId}`。这条线程循环做三件事：

1. 推进定时器、执行实体的 Update 系统、检查内部 RPC 是否超时；
2. 从队列里取出最多 16 个回调依次执行，包括网络消息、`await` 之后的续体、其他线程投递过来的工作；
3. 队列空了就等待，来了新工作再被唤醒。

所以在同一个 Scene 里：

- 消息处理器、定时器回调、事件处理器**不会同时执行**，访问本 Scene 的实体和组件不用加锁。
- `await` 之后的代码回到本 Scene 的线程上继续执行。
- 不要阻塞线程。`Thread.Sleep`、`.Result`、`.Wait()` 或者长时间的同步计算，会拖慢整个 Scene 的消息和定时器。要等待时用 `await scene.TimerScheduler.WaitAsync(...)`。

不同 Scene 在不同线程上，**不要直接访问别的 Scene 的实体或组件**，跨 Scene 用 `scene.PeerMessenger` 发消息，见 [服务器间通信（PeerMessenger）](../03-Networking/05-InnerMessaging.md)。

在其他线程上拿到回调时（比如第三方库在线程池里回调），要先投递回 Scene 线程再操作：

```csharp
scene.Context.Post(() =>
{
    // 这里已经回到 scene 自己的线程，可以安全地读写它的组件。
    // Scene 关闭后投递的回调不会再执行。
    scene.GetComponent<MapState>().MapData = "updated";
});
```

## 3. 常用成员

业务代码一般从消息处理器的参数（`Session.Scene`、`PeerRPC` 的 `scene` 参数）或实体的 `Entity.Scene` 拿到 Scene。

```csharp
// ── 基本信息 ──
string type   = scene.SceneType;      // 配置里的 type
uint id       = scene.SceneConfigId;  // 配置里的 id
var config    = scene.SceneConfig;    // 这个 Scene 的完整配置（SceneConfig）
var peerId    = scene.PeerId;         // Scene 自己的地址，由进程 Id 和 Scene Id 组成，其他 Scene 用它给你发消息
var process   = scene.Process;        // 所在进程，Process.Id、Process.MachineId 可用
var world     = scene.World;          // 所属 World，用它访问数据库；World 没配置数据库时为 null
bool closed   = scene.IsDisposed;     // Scene 是否已关闭

// ── 组件：Scene 可以像实体一样挂组件，按 Scene 保存的状态就放在组件上 ──
scene.AddComponent<MapState>();
var state = scene.GetComponent<MapState>();
var same  = scene.GetOrAddComponent<MapState>();
scene.RemoveComponent<MapState>();

// ── 实体表：按 PeerId 查找本 Scene 里的实体。登记和移除由框架在创建、销毁实体时完成，业务代码一般只查找 ──
var entity = scene.GetEntity(entityPeerId);                        // 找不到返回 null
if (scene.TryGetEntity<Player>(entityPeerId, out var player)) { }  // 注意：类型不符时抛 InvalidCastException，不会返回 false
```

Scene 上的调度器，每个都只属于这个 Scene，在 Scene 线程上使用：

| 成员 | 用途 | 文档 |
|------|------|------|
| `TimerScheduler` | 等待、一次性和重复定时器 | [定时器](../04-CoreSystems/04-Timer.md) |
| `EventScheduler` / `AwaiterScheduler` | 发布事件；异步等待某个事件 | [事件系统](../04-CoreSystems/02-Event.md) / [EventAwaiter](../04-CoreSystems/03-EventAwaiter.md) |
| `CoroutineLockScheduler` | 协程锁，让同一资源上的异步流程排队 | [协程锁](../04-CoreSystems/06-CoroutineLock.md) |
| `EntitySystemScheduler` | 驱动实体的生命周期系统 | [Entity 实体与组件](../04-CoreSystems/01-Entity.md) |
| `PeerMessenger` | 向其他 Scene 或实体 `Send` / `Call` | [服务器间通信](../03-Networking/05-InnerMessaging.md) |
| `RoamingScheduler` / `TerminusScheduler` | 漫游的源端和目标端 | [漫游与传送](../03-Networking/06-Roaming.md) |

## 4. SceneLifecycle

需要在 Scene **开始对外服务之前**准备数据（加载地图、预热缓存），或者在**关闭时**保存数据，就写一个 `SceneLifecycle`。下面的例子来自 `Demo/DotNet/Server/Handler/MapSceneLifecycle.cs`：

```csharp
using Fantasy.Assembly;
using Fantasy.Tasks;

namespace Fantasy.Handler;

// 标上 [Collectible] 后，源码生成器自动收集，不需要手动注册：
//   [Collectible("Map")]       只用于 Map 类型的 Scene
//   [Collectible("Gate,Map")]  用于多种 Scene，逗号分隔
//   [Collectible]              用于所有 Scene
// 每种 Scene 最多匹配一个 SceneLifecycle，匹配到多个时启动失败，错误信息会列出这些类名。
[Collectible("Map")]
public sealed class MapSceneLifecycle : SceneLifecycle
{
    // 实例在每次调用时重新创建（热重载后调用的是新代码），OnCreate 和 OnDestroy 拿到的不是同一个对象，
    // 所以不要把状态存在字段里，放到 Scene 的组件上。

    // 在 Scene 自己的线程上执行。框架等它完成后，才开始监听端口、让其他 Scene 看到这个 Scene，
    // 所以这里准备好的数据，之后的消息处理器都能直接用。
    // 抛异常等于 Scene 创建失败，整个服务器启动失败。
    protected override async FTask OnCreate(Scene scene)
    {
        await scene.TimerScheduler.WaitAsync(100); // 模拟从数据库或配置里异步加载
        scene.AddComponent<MapState>().MapData = $"map data of Map {scene.SceneConfigId}";
    }

    // 关闭时最先执行，这时网络、定时器、数据库、Messenger 都还能用，适合保存数据、通知其他 Scene。
    // 框架会一直等它完成，外部等待要自己加超时，否则进程退不出去。抛异常只记日志，不影响关闭。
    protected override async FTask OnDestroy(Scene scene)
    {
        var state = scene.GetComponent<MapState>();
        await scene.TimerScheduler.WaitAsync(10); // 模拟保存
    }
}

// 挂在 Map Scene 上的状态组件。
public sealed class MapState : Fantasy.Entitas.Entity
{
    public string MapData;
}
```

### 执行顺序

**启动时**，同一进程里的 Scene 逐个创建，一个 Scene 的 `OnCreate` 和端口监听都完成后，才开始创建下一个。创建顺序**不保证**和配置里的书写顺序一致，不要依赖它。

```text
初始化各调度器 → 创建 Scene 线程 → 登记到 Process
→ await OnCreate → 开始监听外网 / 内网端口 → 加入 Scene 目录，对其他 Scene 可见
```

**关闭时**：

```text
停止 Scene 上线 / 下线通知 → await OnDestroy → 关闭漫游 → 关闭网络监听
→ 销毁 Scene 上的组件，再销毁其他实体 → 关闭数据库和各调度器，Scene 线程退出
```

几个容易踩坑的地方：

- **`OnCreate` 期间可能收到消息**：这时客户端和其他进程连不进来，但 Scene 已经登记到 `Process`，同一个 `Process` 里已经启动的 Scene 可能直接投递消息过来，这些消息会在 `OnCreate` 的 `await` 间隙被处理。所以处理器里读 `OnCreate` 准备的数据时，仍要做空判断。
- **`OnCreate` 里别依赖其他 Scene 已就绪**：自己发出的 `Call` 能收到回复，但还没轮到创建的 Scene 既没创建，也没开始监听。
- **`OnCreate` 失败时不调用 `OnDestroy`**：组件、实体、网络、数据库照常清理，只有 `OnCreate` 里自己打开、只做了一半的外部资源（文件、第三方连接等），要在 `OnCreate` 里用 `try/catch` 处理。

另外有两个按 Scene 类型生效的生命周期基类，同样用 `[Collectible]` 收集，和 `SceneLifecycle` 可以同时存在：`SceneDiscoveryLifecycle` 接收其他 Scene 上线、下线的通知，见 [服务发现](../05-Advanced/01-SceneDiscovery.md)；`MongoDatabaseLifecycle` 用来自定义 MongoDB 客户端，见 [数据库（MongoDB）](05-Database.md)。

## 相关文档

- [Entity 实体与组件](../04-CoreSystems/01-Entity.md)
- [服务器间通信（PeerMessenger）](../03-Networking/05-InnerMessaging.md)
- [热重载](../05-Advanced/04-HotReload.md)
