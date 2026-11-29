<!-- 由 Docs/04-CoreSystems/06-CoroutineLock.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 协程锁

Scene 是单线程的，但单线程不等于没有并发问题：`async` 方法在每个 `await` 处都会让出执行，同一个 Scene 的其他消息会插进来。多个异步流程读写同一份数据时，要用协程锁让它们排队执行。协程锁只在服务器端有，依附于 `Scene`。异步本身的写法见 [FTask 异步](ftask.md)。

## 1. 为什么需要锁，以及怎么用

“读 → 等待 → 写”的代码，在两个请求交错时会出错：

```text
请求 A：读取金币 = 100 ──await 查询价格──────────────► 写入 100 - 80 = 20
请求 B：        读取金币 = 100 ──await 查询价格──► 写入 100 - 80 = 20
结果：花了两次 80，金币只扣了一次
```

协程锁按 key 把异步流程排成队：同一个 key 同一时间只有一个持有者，后来的在 `await` 处排队，前一个释放后按先来先得的顺序轮到下一个，不同 key 之间互不影响。key 分两级，**两级都相同**的调用才会互相等待：

- `lockDuty`：锁的分类，比如背包、邮件。是 `long`，定义成常量，或者用 `HashCodeHelper.ComputeHash64("Game.Bag")`（命名空间 `Fantasy.Helper`）从字符串算出来，统一管理，避免不同业务意外共用一个分类。
- `waitForId`：同一分类下要排队的对象，比如玩家 Id、公会 Id。

```csharp
private const long BagLock = 1;

public static async FTask<bool> Buy(Scene scene, long playerId, int price)
{
    // 拿到的 WaitCoroutineLock 就是持有凭证，Dispose 即释放。用 using 包住临界区，return 和异常路径都会释放。
    //   tag 是诊断标记，会写进超时异常的信息里，定位问题快得多。
    //   timeOut 是排队超时，默认 30000 毫秒。超时时这个等待者抛 TimeoutException，不影响当前持有者和其他排队者；
    //   已经拿到锁的不会再超时。timeOut ≤ 0 直接以 TimeoutException 失败。
    //   Scene 关闭后调用，在调用处同步抛 ObjectDisposedException。
    using (await scene.WaitCoroutineLock(BagLock, playerId, tag: "Bag.Buy", timeOut: 5000))
    {
        // 临界区尽量短，只放需要原子性的“读 → 等待 → 写”，日志、推送放到锁外面
        var gold = await LoadGold(scene, playerId);
        if (gold < price) return false;
        await SaveGold(scene, playerId, gold - price);
        return true;
    }
    // using var coroutineLock = await scene.WaitCoroutineLock(...); 的写法则一直持有到方法结束。
}
```

锁的行为：

- **没有竞争时同步获得锁**，不创建超时定时器。
- **前一个释放后，下一个不会在 `Dispose` 里被同步唤醒**，而是投递到 Scene 的队列里，下一次处理队列时才获得锁。这是为了避免在 `Dispose` 的调用栈里递归执行别人的代码，顺序仍然严格先来先得。
- **不可重入**：同一个协程对同一个 key 加两次锁，第二次会排在自己后面，一直等到超时。需要嵌套调用时，只在最外层加锁。
- **凭证是池化对象**：`Dispose` 后会被其他等待者复用，所以 `Dispose` 之后不要保留这个引用，也不要再 `Dispose` 一次，否则可能释放**别人的**锁。
- **Scene 关闭后**：已经在排队的等待者不再被唤醒，持有者 `Dispose` 不会抛异常。

## 2. 获得和释放不在同一个方法里

少数情况下，获得锁和释放锁不在同一个方法里，这时用 `scene.ReleaseCoroutineLock(lockDuty, waitForId)` 释放这个 key 当前的持有者。能用 `using` 时都优先用 `using`。

- 这个 key 从没加过锁、或者队列为空时，它什么都不做。
- 只能在持有者已经恢复执行之后调用。在“上一个刚释放、下一个还没被唤醒”的间隙调用，会抛 `InvalidOperationException("Only a holding coroutine lock can be released.")`。
- 用它释放过的锁，**不能**再对凭证调用 `Dispose`，也不能用 `using` 包住，因为凭证已经被回收、可能已被别人复用。

## 3. 独立的协程锁对象

组件要自己管理一组锁、销毁时一起清理时，用 `scene.CreateCoroutineLock(lockDuty)` 创建一个不注册到 Scene 调度器的锁对象。框架的 MongoDB 封装就是这样，对同一个实体 Id 的读写排队执行：

```csharp
using Fantasy.Helper; // HashCodeHelper

public sealed class GuildService : IDisposable
{
    private CoroutineLock _lock;

    public GuildService(Scene scene) => _lock = scene.CreateCoroutineLock(HashCodeHelper.ComputeHash64("Game.Guild"));

    public async FTask AddMember(long guildId, long playerId)
    {
        // Wait 的参数和 WaitCoroutineLock 一样。区别是 Scene 关闭后它不会同步抛异常，而是在 await 时抛 ObjectDisposedException。
        // 释放某个 id 的持有者用 _lock.Release(waitForId)，限制和 ReleaseCoroutineLock 相同。
        using (await _lock.Wait(guildId, tag: "Guild.AddMember"))
        {
            await _lock.Scene.TimerScheduler.WaitAsync(20);
        }
    }

    // 还有持有者或排队者时 Dispose 会抛 InvalidOperationException（... while it is in use），
    // 要等所有 using 块都结束、所有排队者都拿到锁或超时之后再 Dispose。
    public void Dispose()
    {
        var coroutineLock = _lock;
        _lock = null;
        coroutineLock?.Dispose();
    }
}
```

## 相关文档

- [FTask 异步](ftask.md)
- [Scene 与生命周期](scene-lifecycle.md)：Scene 的线程模型
- [数据库（MongoDB）](database.md)：同一个 Id 的读写自动排队，就是用协程锁实现的
