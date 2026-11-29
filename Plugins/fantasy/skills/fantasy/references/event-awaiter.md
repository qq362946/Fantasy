<!-- 由 Docs/04-CoreSystems/03-EventAwaiter.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# EventAwaiter

[事件系统](event.md)是“有事发生就通知处理器”。有时业务流程需要反过来，**停下来等某件事发生，然后从原地继续**，比如：

- 玩家进入地图后，等客户端上报“加载完成”再开始推送；
- 匹配时等对手确认，超时就取消匹配；
- 等某个异步准备工作完成后，再继续处理请求。

`scene.AwaiterScheduler` 提供按类型等待和通知，支持超时和取消。它和事件系统一样只在**当前 Scene** 内有效，只在服务器包里有。

## 1. 等待与通知

```csharp
using Fantasy;
using Fantasy.EventAwaiter;
using Fantasy.Tasks;

// 等待的“事件”是一个 struct，按类型匹配
public readonly record struct ClientLoaded(long PlayerId);

// 等待方：最多等 10 秒（超时单位毫秒，必须 > 0，否则抛 ArgumentException）。
// 不带超时的 Wait<T>() 只会在收到通知、被取消或 Scene 销毁时结束，漏掉一次通知就会永远挂起，所以尽量带超时。
var result = await scene.AwaiterScheduler.Wait<ClientLoaded>(10_000);

// 超时、取消都不抛异常，所有结局都通过 ResultType 返回
switch (result.ResultType)
{
    case EventAwaiterResultType.Success:  // 收到通知，Value 有效；其他情况 Value 是 default
        Log.Info($"玩家 {result.Value.PlayerId} 加载完成");
        break;
    case EventAwaiterResultType.Timeout:  // 超时
        break;
    case EventAwaiterResultType.Cancel:   // 传入的 FCancellationToken 被取消
        break;
    case EventAwaiterResultType.Destroy:  // Scene 正在关闭。不要再访问网络、数据库这些即将关闭的资源，直接返回
        break;
}

// 通知方：比如在收到客户端上报的消息处理器里
scene.AwaiterScheduler.Notify(new ClientLoaded(playerId));
```

## 2. 规则

| 规则 | 说明 |
|------|------|
| 按类型匹配 | `Notify<T>` 只唤醒 `Wait<T>`，不同的 `T` 互不影响 |
| 广播 | 一次 `Notify<T>` 唤醒**当前所有**等待 `T` 的等待者，它们拿到同一个值，按调用 `Wait` 的先后顺序被唤醒 |
| 不缓存 | `Notify` 时没有等待者，这次通知直接丢弃，之后再 `Wait` 收不到它 |
| 一次性 | 每次 `Wait` 只结束一次（成功、取消、超时、销毁四选一），之后的 `Notify` 不再影响它 |
| 重入 | 被唤醒后在续体里再次 `Wait<T>`，不会被正在进行的这次 `Notify` 唤醒，而是等下一次 |
| 异常隔离 | 某个等待者的续体抛异常只记日志，不影响同一批的其他等待者 |
| Scene 销毁 | Scene 关闭时，所有没结束的等待都以 `Destroy` 结束，之后再调用 `Wait` 也立刻返回 `Destroy` |
| 线程 | 只在所属 Scene 的线程上调用 `Wait` / `Notify` |
| 热重载 | 不涉及程序集，正在进行的等待在热重载前后保持不变 |

因为通知不缓存，**如果通知可能先于等待到达**，就先把状态记下来（比如写进组件），`Wait` 之前先检查，已经就绪就不用等了。

`SceneLifecycle.OnDestroy` 执行时 EventAwaiter 还能用（它在 `OnDestroy` 完成后才关闭），但这时**不要用没有超时的 `Wait`**：框架会一直等 `OnDestroy` 完成，一个等不到的通知会让关闭流程卡住。

## 3. 取消

```csharp
// 玩家主动退出匹配时，调用 token.Cancel()，等待以 Cancel 结束；传入时已经取消的，立即返回 Cancel。
// 同一个令牌可以用在多个等待上，取消时只结束用了这个令牌的等待。
var token = FCancellationToken.ToKen; // 从缓存里取一个新令牌

var result = await scene.AwaiterScheduler.Wait<OpponentConfirmed>(30_000, token);
var confirmed = result.ResultType == EventAwaiterResultType.Success;

// 用完调用 Dispose 归还缓存，之后不要再用这个令牌。
// Dispose 会先执行一次 Cancel，所以要等所有用这个令牌的 Wait 都结束后再 Dispose，否则还在等的会以 Cancel 结束。
token.Dispose();
```

## 4. 等某一个对象

`Notify` 按类型广播，不会按玩家、房间等 Key 过滤。多个玩家同时在等 `ClientLoaded` 时，任何一个玩家的通知都会唤醒所有等待者。要等“某一个玩家”，就检查 `Value`，不是自己的就继续等：

```csharp
while (true)
{
    var result = await scene.AwaiterScheduler.Wait<ClientLoaded>(10_000, token);
    if (result.ResultType != EventAwaiterResultType.Success) return false; // 超时、取消、销毁
    if (result.Value.PlayerId == playerId) return true;                     // 是自己的通知
    // 别人的通知，继续等
}

// 注意：每次重新 Wait 都重新计时，所以这里的 10 秒是两次通知之间的最长间隔，不是总时长。
// 要严格的总超时，就用 FCancellationToken 配合定时器，到点调用 Cancel()。
// 等待者很多、通知很频繁时，更推荐给每个对象单独维护状态（比如放在实体组件上），而不是让所有等待者被同一类通知反复唤醒。
```

## 5. 和事件系统怎么选

| 场景 | 用哪个 |
|------|--------|
| 某件事发生后要执行若干互相独立的副作用（记日志、发奖励、更新排行） | 事件系统 |
| 发布者不关心谁来处理、处理几个 | 事件系统 |
| 处理逻辑要随热重载更新 | 事件系统 |
| 一段异步流程要暂停，直到某件事发生，再从原地继续 | EventAwaiter |
| 需要超时、取消 | EventAwaiter |

两者可以组合：在事件处理器里调用 `scene.AwaiterScheduler.Notify(...)`，把“事件发生”转成“唤醒等待者”。

## 相关文档

- [事件系统](event.md)
- [定时器](timer.md)
- [FTask 异步](ftask.md)：`FCancellationToken`
- [Scene 与生命周期](scene-lifecycle.md)
