<!-- 由 Docs/04-CoreSystems/04-Timer.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 定时器

每个 Scene 自带一个 `scene.TimerScheduler`（命名空间 `Fantasy`），用来做三件事：

- **异步等待**：`await WaitAsync(1000)`，等 1 秒再往下执行；
- **一次性定时器**：到时间执行一次回调；
- **重复定时器**：每隔一段时间执行一次，直到被移除。

所有时间单位都是**毫秒**。定时器由 Scene 的主循环驱动，回调和 `await` 之后的代码都在这个 Scene 的线程上执行，可以直接访问 Scene 和实体，不用加锁。内部用单调时钟计时，不受系统时间被修改的影响。各 Scene 的定时器互不影响，只在 Scene 自己的线程上使用。

本文讲的是服务器端。Unity 客户端有一个简化版本，见最后一节。

## 1. 异步等待

```csharp
// 等一段时间（相对时间）
await scene.TimerScheduler.WaitAsync(1000);

// 等到某个时间点（绝对时间：毫秒级 UTC 时间戳，和 TimeHelper.Now 同一基准；TimeHelper 在命名空间 Fantasy.Helper）
await scene.TimerScheduler.WaitTillAsync(TimeHelper.Now + 60_000);

// 两个方法都返回 FTask<bool>：
//   true   正常等到时间；time ≤ 0 或 tillTime 已经过去时立即返回 true（这时不检查取消令牌）
//   false  取消令牌在等待期间被 Cancel()；传入时令牌已经取消；调用时 Scene 的定时器已经关闭
if (!await scene.TimerScheduler.WaitAsync(5000, token))
{
    return; // 被取消，或者 Scene 正在关闭
}
```

线性的“等一下再做”逻辑，写成 `await WaitAsync` 比嵌套回调清楚。可能被打断的等待，就传一个 `FCancellationToken`：

```csharp
public sealed class Countdown : Entity
{
    public FCancellationToken Token;

    public async FTask Start(int seconds)
    {
        Stop();
        var token = Token = FCancellationToken.ToKen; // 从缓存里取一个令牌

        for (var i = seconds; i > 0; i--)
        {
            if (!await Scene.TimerScheduler.WaitAsync(1000, token)) return; // 被打断
            Log.Debug($"倒计时 {i}");
        }
    }

    public void Stop()
    {
        // 取消是同步的：Cancel() 返回之前，被取消的 WaitAsync 已经以 false 完成，对应的定时器也已移除。
        // 等待已经正常完成后再 Cancel 没有任何影响。同一个令牌可以传给多个等待，一次 Cancel 全部取消。
        Token?.Cancel();
        Token = null;
        // 令牌 Dispose 后会回到缓存，可能被发给别人，Dispose 之后不要再持有它。
    }
}
```

`WaitAsync` 没有返回 Id，只能用令牌取消。

## 2. 一次性与重复定时器

```csharp
var timer = scene.TimerScheduler;

// 一次性：只触发一次，触发后自动移除。
//   不会提前触发；同样的延时按注册顺序触发。
//   time ≤ 0 在下一次 Update 时触发，不会在调用里立即执行；回调里再注册 0 延时也推到下一轮，不会死循环。
var onceId = timer.OnceTimer(3000, () => Log.Info("3 秒后"));
timer.OnceTillTimer(TimeHelper.Now + 10_000, () => Log.Info("到点了")); // tillTime 早于现在抛 ArgumentException

// 重复：每隔 time 毫秒执行一次，不会自己停，不用时一定要移除，否则一直执行到 Scene 关闭。
//   time < 0 抛 ArgumentException；time = 0 表示每轮主循环触发一次，相当于每帧回调，必须足够轻量。
//   下次触发时间从本次实际触发的时刻算起：某次因为 Scene 繁忙被推迟，后面整体顺延，不补发错过的次数。
//   要严格对齐时钟（比如整点结算），就用 OnceTillTimer 每次算下一个时间点。
//   回调抛异常只记日志，定时器继续执行。运行中不能改间隔，要改就 Remove 后重新注册。
var tickId = timer.RepeatedTimer(5000, () => Log.Debug("tick"));

// 取消：所有注册方法都返回 long 类型的 Id。
//   成功返回 true；已经触发过的一次性定时器、已移除的、Id 为 0 或不存在的、Scene 定时器已关闭时都返回 false，不抛异常。
//   被移除的定时器保证不会再触发：回调 A 里移除了同一批到期的 B，B 也不会执行。
timer.Remove(onceId);
timer.Remove(ref tickId); // 推荐：顺便把变量清零，重复调用安全，也能用 tickId != 0 判断“有没有定时器在跑”

// 可以在回调里移除自己
var count = 0;
long id = 0;
id = timer.RepeatedTimer(500, () =>
{
    if (++count == 3) timer.Remove(ref id); // 执行 3 次后停止
});
```

`OnceTimer` 不检查 `action` 是否为 `null`，传了 `null` 会在到期时抛 `NullReferenceException`，被记成错误日志。

## 3. 事件型定时器

泛型重载不接收回调，而是接收一个 `struct` 事件数据。到期时框架在 Scene 上发布这个事件，交给对应的 [事件处理器](event.md)。适合到期逻辑比较多、想单独写成类的场合，内部用对象池，没有 lambda 的闭包分配。

```csharp
public readonly record struct RefreshShopTimer(uint SceneConfigId);

// 到期时调用的是 scene.Publish，所以只会触发同步处理器 EventSystem<T>，AsyncEventSystem<T> 不会被触发。
// 处理器要标 [Event]，Scene 类型要包含注册定时器的 Scene。没有匹配的处理器时，到期什么都不发生，也不报错。
// 处理器里需要异步逻辑时，在 Handler 里启动一个 FTask 并调用 .Coroutine()，或者改用 Action 形式的定时器。
[Event("Map")]
public sealed class RefreshShopTimerHandler : EventSystem<RefreshShopTimer>
{
    protected override void Handler(RefreshShopTimer self) => Log.Info($"Map {self.SceneConfigId} 刷新商店");
}

// 事件数据在注册时复制保存，RepeatedTimer<T> 每次发布的都是同一份。返回的也是 Id，用 Remove 取消。
scene.TimerScheduler.OnceTimer(10 * 60_000, new RefreshShopTimer(scene.SceneConfigId));
var id = scene.TimerScheduler.RepeatedTimer(10 * 60_000, new RefreshShopTimer(scene.SceneConfigId));
```

## 4. 绝对时间与 TimerNow

`OnceTillTimer` 和 `WaitTillAsync` 的 `tillTime` 是墙上时钟的时间戳，而定时器内部用单调时钟，所以每次调用都要读两个时钟来换算。两个时钟的毫秒边界不同步，**连续几次传同一个 `tillTime`，算出的到期时间可能差 1 毫秒**，后注册的可能先触发。

要“同一时刻到期、严格按注册顺序触发”，先取一份快照，传给同一批调用：

```csharp
var now = TimerScheduler.Now; // 快照只能传给带 now 参数的重载，没有其他用途
scene.TimerScheduler.OnceTillTimer(now, openTime, () => Log.Info("第一阶段"));
scene.TimerScheduler.OnceTillTimer(now, openTime, () => Log.Info("第二阶段"));

// tillTime 早于快照时间时：OnceTillTimer(now, ...) 抛 ArgumentException，WaitTillAsync(now, ...) 立即返回 true。
// 快照取得早一点没关系，换算出的到期时间已经过去的，会在下一次 Update 触发。
```

> **注意**：不带 `now` 的 `OnceTillTimer(tillTime, ...)` 会在方法里**再读一次时钟**。如果 `tillTime` 可能恰好就是“现在”（比如 `Math.Max(目标时间, TimeHelper.Now)`），两次读时钟之间哪怕过了 1 毫秒，也会抛出 `ArgumentException: new once time too small`。这时要先取 `var now = TimerScheduler.Now;`，**之后**再用 `TimeHelper.Now` 算 `tillTime`，然后调用 `OnceTillTimer(now, tillTime, ...)`。看到这个异常，也检查一下传的是不是毫秒级时间戳：传成了秒级时间戳或者相对时间，也会报这个错。

## 5. 运行机制

Scene 主循环每一轮先推进定时器，再处理最多 16 个排队的回调，队列空时最多等 1 毫秒。所以：

- 定时器**不会提前**，但可能**稍晚**触发：空闲时一般在 1 毫秒量级；Scene 在执行耗时的同步代码时，会一直推迟到它执行完。对精度要求高的逻辑，在回调里用实际时间计算，不要依赖单次触发的时刻。
- 所有回调在 Scene 线程上**串行**执行。回调里不要做长时间的同步操作（大循环、同步 IO），否则会拖慢整个 Scene，包括其他定时器和消息。
- 每个到期回调单独 `try/catch`，抛异常只记日志，同一批的其他定时器照常执行。
- `await WaitAsync` 之后的代码抛的异常，存进外层 `async FTask` 返回的 `FTask`，由 `await` 它的调用方处理。**既没有被 `await`、也没有调用 `.Coroutine()` 的 `async FTask`，异常会静默丢失**，不需要等待结果的异步方法要用 `.Coroutine()` 启动，见 [FTask 异步](ftask.md)。

这些带超时参数的 API 内部已经用定时器实现了超时，直接用它们的参数，不用自己再包一层 `WaitAsync`：`AwaiterScheduler.Wait<T>(timeout)`（[EventAwaiter](event-awaiter.md)）、`WaitCoroutineLock(..., timeOut)`（[协程锁](coroutine-lock.md)）、漫游的 `roaming.migrateTimeout`。

## 6. Scene 关闭时

- `SceneLifecycle.OnDestroy` 最先执行，这时定时器完全正常，`await WaitAsync` 能正常等到。
- 之后 Scene 依次关闭漫游、网络，销毁组件和实体，关闭数据库，期间注册定时器不会报错。然后 Scene 的主循环停止，再也没有东西驱动定时器，最后定时器关闭。所以**在 `OnDestroy` 或 `DestroySystem` 里新注册的定时器一定不会触发**，收尾逻辑直接同步执行，或者在 `OnDestroy` 里 `await` 完成。
- 定时器关闭后：
  - 没触发的定时器全部丢弃；
  - **正在 `await` 的 `WaitAsync` 不会被唤醒**，随状态机一起被回收，所以不要把关服时要做的清理、保存写在 `await WaitAsync` 后面，要放进 `OnDestroy` 或 `DestroySystem`；
  - 新的 `WaitAsync` 立即返回 `false`；
  - 新注册定时器抛 `ObjectDisposedException`；
  - `Remove` 返回 `false`。

## 7. 实体上的定时器

最常见的用法是把定时器挂在实体上：创建时注册，**销毁时一定移除**。实体是池化对象，销毁后定时器还在的话，回调拿到的可能是一个已经被复用的实体。

```csharp
// 中毒 Buff：每秒造成一次伤害，到期自动移除
public sealed class PoisonBuff : Entity
{
    public int DamagePerSecond;
    public long TickTimerId;    // Id 存在实体字段里
    public long ExpireTimerId;

    public void Start(int damagePerSecond, long durationMs)
    {
        DamagePerSecond = damagePerSecond;
        TickTimerId = Scene.TimerScheduler.RepeatedTimer(1000, () => Log.Debug($"中毒伤害 {DamagePerSecond}"));
        ExpireTimerId = Scene.TimerScheduler.OnceTimer(durationMs, () =>
        {
            ExpireTimerId = 0; // 一次性定时器触发后已经自动移除，清零，Destroy 里就不会再去移除它
            Dispose();
        });
    }
}

// 无论是到期、被驱散还是宿主下线，销毁时都移除定时器，不留悬空的回调
[Entity("Map")]
public sealed class PoisonBuffDestroySystem : DestroySystem<PoisonBuff>
{
    protected override void Destroy(PoisonBuff self)
    {
        self.Scene.TimerScheduler.Remove(ref self.TickTimerId);
        self.Scene.TimerScheduler.Remove(ref self.ExpireTimerId);
        self.DamagePerSecond = 0; // 池化对象，清掉字段
    }
}

// 使用：挂 10 秒的中毒；提前驱散就直接移除组件
player.AddComponent<PoisonBuff>().Start(damagePerSecond: 5, durationMs: 10_000);
player.RemoveComponent<PoisonBuff>();
```

## 8. 客户端的定时器

- **.NET 客户端**：不对外提供定时器 API。
- **Unity 客户端**：`Client.TimerScheduler`，在 `Client.Start()` 时创建，关闭客户端后为 `null`。只有四个成员：
  - `OnceTimer(time, action)`：`action` 为 `null` 抛 `ArgumentNullException`；
  - `RepeatedTimer(time, action)`：`time ≤ 0` 抛 `ArgumentException`；
  - `Remove(id)`；
  - `Count`。

  没有 `WaitAsync`、`OnceTillTimer`、泛型事件重载和 `Remove(ref)`，并且只能在主线程使用。

```csharp
public sealed class HeartbeatHint : MonoBehaviour
{
    private long _timerId;

    private void Start() => _timerId = Client.TimerScheduler.RepeatedTimer(5000, () => Debug.Log("5 秒过去了"));

    private void OnDestroy() => Client.TimerScheduler?.Remove(_timerId); // 客户端已关闭时 TimerScheduler 为 null
}
```

## 相关文档

- [Scene 与生命周期](scene-lifecycle.md)
- [事件系统](event.md) / [EventAwaiter](event-awaiter.md)
- [FTask 异步](ftask.md)：`FCancellationToken`、`.Coroutine()`
- [Entity 实体与组件](entity.md)
