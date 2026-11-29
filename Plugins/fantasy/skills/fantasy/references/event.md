<!-- 由 Docs/04-CoreSystems/02-Event.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 事件系统

事件系统用来解耦“发生了某件事”和“谁要对这件事做出反应”：发布者只管在 Scene 上发布事件，所有关心它的处理器都会被调用，发布者不用知道有谁、有几个。比如玩家升级时，记日志、发奖励、更新排行榜各写一个处理器，升级逻辑里只发布一次 `PlayerLevelUp`。

事件只在**当前 Scene** 内传递：Gate 上发布的事件，Map 上的处理器收不到。跨 Scene 用 [服务器间通信](inner-messaging.md)。要在异步流程里停下来等某件事发生，用 [EventAwaiter](event-awaiter.md)。事件系统只在服务器包里有。

## 1. 定义事件、写处理器、发布

```csharp
using Fantasy;
using Fantasy.Tasks;

// 事件数据的类型就是事件的“名字”，处理器按类型匹配。推荐 readonly struct / readonly record struct：没有分配，也不会被处理器改掉。
// 一个事件一个类型，不要用一个通用的 GameEvent { int Type; object Data; } 再 switch。
public readonly record struct PlayerLevelUp(long PlayerId, int OldLevel, int NewLevel);

// 同步处理器继承 EventSystem<T>，异步处理器继承 AsyncEventSystem<T>，都要标 [Event]。
// 忘了标 [Event] 不会报错，只是永远不被调用。处理器“没反应”时，先查这一点。
[Event] // 所有 Scene 都生效
public sealed class PlayerLevelUp_Log : EventSystem<PlayerLevelUp>
{
    protected override void Handler(PlayerLevelUp self)
    {
        Log.Info($"玩家 {self.PlayerId} 从 {self.OldLevel} 级升到 {self.NewLevel} 级");
    }
}

[Event("Map")] // 只在 type 为 Map 的 Scene 上生效
public sealed class PlayerLevelUp_Reward : AsyncEventSystem<PlayerLevelUp>
{
    protected override async FTask Handler(PlayerLevelUp self)
    {
        await FTask.CompletedTask; // 可以 await 数据库、内网调用等
    }
}

// 发布：scene.Publish / scene.PublishAsync，等价于 scene.EventScheduler.Publish / PublishAsync。
var data = new PlayerLevelUp(playerId, 9, 10);
scene.Publish(data);            // 只调用同步处理器，返回时它们都已执行完
await scene.PublishAsync(data); // 只调用异步处理器，等它们全部完成
```

> **注意：`Publish` 和 `PublishAsync` 是两条独立的通道。**`Publish` 只调用 `EventSystem<T>`，`PublishAsync` 只调用 `AsyncEventSystem<T>`，互不触发。同一个事件既有同步处理器又有异步处理器时，两个都要调用。比如只有同步处理器时写了 `await PublishAsync(...)`，处理器不会被调用，这是最常见的错误。

## 2. `[Event]` 与处理器的规则

```csharp
[Event]              // 本进程内所有 Scene
[Event("Gate")]      // 只在 type 为 Gate 的 Scene 上（Fantasy.jsonc 里 Scene 的 type，区分大小写）
[Event("Gate,Map")]  // 多种 Scene，逗号分隔
```

- 一个 Scene 上某个事件的处理器，是所有不带参数的 `[Event]` 处理器，加上标了这个 Scene 类型的处理器。
- 处理器可以经过自己的中间基类继承 `EventSystem<T>` / `AsyncEventSystem<T>`，但必须继承这两个基类之一，只实现 `IEvent<T>` 接口的不会注册。
- 处理器类不能是 `abstract`，要有同程序集可访问的无参构造函数，因为生成的代码会直接 `new` 它。在 `abstract` 类上标 `[Event]` 会让生成的代码编译失败。
- **同一个处理器类在进程里只有一个实例**，所有匹配的 Scene 共享它，而不同 Scene 在不同线程上。所以不要在处理器字段里存状态，状态放到 Scene 或实体的组件上。
- 处理器所在的程序集要在启动时初始化，见 [启动服务器 · 多个程序集](startup-server.md#多个程序集)。

## 3. 执行规则

| | `Publish`（同步） | `PublishAsync`（异步） |
|---|---|---|
| 调用的处理器 | `EventSystem<T>` | `AsyncEventSystem<T>` |
| 执行方式 | 在当前调用里逐个执行，返回时全部执行完 | 依次启动每个处理器，然后等全部完成 |
| 处理器抛异常 | 记日志（`{事件类型全名} Error {异常}`），不影响其他处理器，也不抛给发布者 | 同左，`await` 不会抛出 |

- **按确切类型匹配**：`T` 由编译期推断，不按基类或接口分发。用基类类型的变量发布，只会找基类的处理器；`EventSystem<Entity>` 也收不到 `PlayerLogin : Entity` 的事件。
- **不要依赖处理器的执行顺序**：多个程序集的处理器合并在一个列表里，热重载后顺序也可能变。确实有先后要求，就合并成一个处理器，或者拆成两个事件依次发布。
- **异步处理器是并发的**：遇到第一个 `await` 之前按顺序运行，之后互相交错，不要让它们互相依赖。
- **处理器的失败不会告诉发布者**。需要拿到处理结果时，用实体做事件数据，让处理器把结果写进去（见下一节）。
- **发布异步事件但不等待**：写 `scene.PublishAsync(data).Coroutine()`，明确表示启动后不等，异常仍然只出现在日志里。
- **只在所属 Scene 的线程上发布**：消息处理器、定时器回调、实体系统、`SceneLifecycle.OnCreate` / `OnDestroy` 里都可以直接发布，`OnCreate` 之前事件调度器已经就绪。不要在 `Task.Run` 或别的 Scene 的线程上调用，要触发另一个 Scene 的逻辑，就给它发一条内网消息，让它在自己的线程上发布。

## 4. 用实体做事件数据

事件要带较多的数据（集合、引用），或者要让处理器把结果写回来时，用一个实体做事件数据，通过带 `isDisposed` 参数的重载发布。普通的 `class` 能写处理器，也能编译通过，但**没有任何 `Publish` 重载能发布它**，只能用 `struct` 或实体。

```csharp
public sealed class BattleSettle : Entity
{
    public long PlayerId;
    public List<int> Rewards = new();
}

[Event("Map")]
public sealed class BattleSettle_Exp : AsyncEventSystem<BattleSettle>
{
    protected override async FTask Handler(BattleSettle self)
    {
        self.Rewards.Add(1001); // 处理器把结果写进事件实体
        await FTask.CompletedTask;
    }
}

var settle = Entity.Create<BattleSettle>(scene);
settle.PlayerId = playerId;
settle.Rewards.Clear(); // 实体默认从对象池创建，复用时字段不保证是空的

// isDisposed：
//   true   处理器全部执行完后框架自动 Dispose；异步时等所有处理器完成，有处理器失败也会销毁。之后不要再访问它
//   false  不销毁，由调用方负责。这里发布者还要读结果，所以传 false，用完自己 Dispose
await scene.PublishAsync(settle, false);
Log.Info(string.Join(",", settle.Rewards));
settle.Dispose();

// 处理器不要把事件实体存到字段、集合或闭包里，事件结束后它可能已经回到对象池被复用。
```

## 5. 热重载

程序集重新加载时，每个 Scene 在自己的线程上把旧处理器换成新程序集里的，卸载程序集时移除它的处理器。已经开始执行的发布不受影响，下一次发布用新的处理器。见 [热重载](hot-reload.md)。

## 相关文档

- [EventAwaiter](event-awaiter.md)：在异步流程里等待某件事发生
- [Entity 实体与组件](entity.md)
- [Scene 与生命周期](scene-lifecycle.md)
