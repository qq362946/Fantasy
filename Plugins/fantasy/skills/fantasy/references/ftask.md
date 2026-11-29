<!-- 由 Docs/04-CoreSystems/05-FTask.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# FTask 异步

业务代码的异步逻辑都用 **`FTask`** 来写。它是框架自带的轻量 awaitable，代替 `System.Threading.Tasks.Task`：任务和 `async` 状态机都从对象池租用，高频调用几乎没有 GC；续体在完成它的那个调用里同步执行，不经过线程池，所以业务代码始终在所属 Scene 的线程上。消息处理器、`SceneLifecycle`、定时器、`PeerMessenger`、数据库这些框架 API 都返回 `FTask`。

`FTask`、`FCancellationToken`、`WaitAll` / `WaitAny` 在服务器、.NET 客户端和 Unity 客户端里 API 相同，都在命名空间 `Fantasy.Tasks`。多个异步流程读写同一份数据、需要排队执行时，见 [协程锁](coroutine-lock.md)。

## 1. FTask 的用法

```csharp
using Fantasy.Tasks;

public static async FTask Refresh(Scene scene)          // 无返回值
{
    await scene.TimerScheduler.WaitAsync(100);
}

public static async FTask<int> GetPrice(Scene scene)    // 有返回值
{
    await scene.TimerScheduler.WaitAsync(10);
    return 100;
}

// 重写框架方法、但实现里不需要 await 时，写 await FTask.CompletedTask 消除“缺少 await”的警告，它同步完成、不分配。
// 它的类型是 FTaskCompleted，不是 FTask，所以非 async 方法里不能 return FTask.CompletedTask。
protected override async FTask Run(Scene scene, G2M_TestEmptyMessage message)
{
    await FTask.CompletedTask;
}

// 非 async 方法直接返回一个已有结果的任务
return FTask<bool>.FromResult(true);
// 非泛型 FTask 没有 FromResult：var task = FTask.Create(); task.SetResult(); return task;
```

和 `Task` 不一样的地方：

| | `Task` | `FTask` |
|---|---|---|
| 能等待几次 | 可以多次 `await`、读 `.Result` | **只能 `await` 一次**，取走结果后对象回到对象池，可能被别人复用。要在多处用结果，就存结果，不要存任务 |
| 同步阻塞取结果 | `.Wait()`、`.Result` | 没有，未完成时调用 `GetResult()` 抛 `NotSupportedException` |
| `Run` | 放到线程池执行 | `FTask.Run(factory)` 只是直接调用 `factory()`，FTask 体系里没有切线程的 API |
| 发出去不等 | `_ = Foo();` | `Foo().Coroutine();` |
| `ConfigureAwait` | 有 | 没有，也不需要 |

在 `async FTask` 里 `await` 普通的 `Task`（MongoDB 驱动、`HttpClient` 等）没问题：Scene 线程装了同步上下文，`Task` 的续体会投递回 Scene 线程。但**不要写 `.ConfigureAwait(false)`**，否则后面的代码会跑到线程池上，再访问 Scene 和实体就不安全了。

业务里不要用 `async void`，也不要在 Scene 逻辑里用 `Task.Run`。

## 2. 手动完成：Create + SetResult

`FTask.Create()` / `FTask<T>.Create()` 相当于 `TaskCompletionSource`：先把任务交给调用方 `await`，之后在别处调用 `SetResult` 或 `SetException` 完成它。常用来把回调式的 API 包装成可以 await 的：

```csharp
public sealed class ConfirmDialog
{
    private FTask<bool> _task;

    public FTask<bool> Show()
    {
        // 默认从对象池租用，被 await 取走结果后自动归还。
        // 如果完成之后还要持有、读取这个任务（比如存成字段让别处查 IsCompleted），就用 Create(false) 创建不池化的。
        _task = FTask<bool>.Create();
        return _task;
    }

    public void OnAnswer(bool ok)
    {
        var task = _task;
        _task = null;          // 先清理自己的状态，最后一步再 SetResult：
        task?.SetResult(ok);   // SetResult 会同步执行等待者的续体，续体里可能又调用了 Show
    }

    public void OnError(Exception e)
    {
        var task = _task;
        _task = null;
        task?.SetException(e); // await 处会重新抛出这个异常
    }
    // 一个任务只能完成一次，重复 SetResult / SetException 抛 InvalidOperationException("The task has been completed")。
}
```

## 3. 启动但不等待：Coroutine()

```csharp
public static void OnPlayerEnter(Scene scene, long playerId)
{
    NotifyOthers(scene, playerId).Coroutine(); // OnPlayerEnter 立即返回，NotifyOthers 继续执行并在结束后归还对象池
}

private static async FTask NotifyOthers(Scene scene, long playerId)
{
    // Coroutine() 不会吞掉异常：
    //   第一个 await 之前抛的异常，从 .Coroutine() 这一行同步抛出；
    //   await 之后抛的异常，从完成这个任务的调用栈抛出（调用 SetResult 的地方），不会回到你的代码里。
    // 所以后台流程要在内部 try/catch。
    try
    {
        await scene.TimerScheduler.WaitAsync(500);
    }
    catch (Exception e)
    {
        Log.Error(e);
    }
}

// 一个 FTask 只能有一个等待者：不要既 await 又 Coroutine()，也不要 Coroutine() 两次。
// 一个 async FTask 既没被 await、也没调用 Coroutine() 时，里面的异常会静默丢失。
```

另一种写法是把返回类型写成 `async FTaskCompleted`：调用后立即开始执行，调用方不用再写 `.Coroutine()`。异常的行为和 `Coroutine()` 一样，方法内部同样要 `try/catch`。`await` 这样的方法会**立即**继续，不等方法体执行完，所以要等结果的场景必须用 `async FTask`。框架内部的 `FVoid` 是 `internal` 的，不能写 `async FVoid`。

## 4. 等待多个任务：WaitAll / WaitAny

```csharp
var tasks = new List<FTask> { LoadTerrain(scene), LoadMonsters(scene), LoadNpcs(scene) };

// 三个并发进行，全部结束后才继续。不会因为某个失败提前结束：全部结束后，有失败的就抛出第一个异常
await FTask.WaitAll(tasks);

// 第一个成功的任务完成就继续，其余的在后台跑完、结果被丢弃。只有全部失败时才抛出第一个异常
await FTask.WaitAny(tasks);

// 只接受非泛型 FTask 的列表，要结果就让每个子任务写到外部变量里。
// 子任务的结果由 WaitAll / WaitAny 取走并归还对象池，传进去之后不要再单独 await 它们，也不要读它们的状态。
// 空列表立即完成。调用返回后列表不再被引用，可以马上 Clear() 复用。
tasks.Clear();
```

## 5. 取消：FCancellationToken

```csharp
// 支持取消的等待：TimerScheduler.WaitAsync / WaitTillAsync（取消后返回 false），AwaiterScheduler.Wait<T>（返回 Cancel）。
// 取消是“结束等待”，不会抛 OperationCanceledException，结果从返回值里看。
public sealed class Channeling // 一个可以被打断的读条
{
    private FCancellationToken _token;

    public async FTask<bool> Start(Scene scene, long durationMs)
    {
        var token = _token = FCancellationToken.ToKen; // 从缓存里取一个令牌，注意拼写是 ToKen

        // 到期返回 true，被打断返回 false。注意 Scene 关闭时也返回 false，所以 false 的意思是“没有正常到期”
        var finished = await scene.TimerScheduler.WaitAsync(durationMs, token);

        if (_token == token)
        {
            _token = null;
            token.Dispose();
        }
        return finished;
    }

    public void Interrupt()
    {
        var token = _token;
        _token = null;
        token?.Dispose(); // 还没取消的话，Dispose 会先 Cancel，再把令牌放回缓存
    }
}

// 其他成员：
//   IsCancel             是否已取消（或已 Dispose）
//   Cancel()             依次执行注册的回调，回调抛的异常只记日志
//   Add(action) / Remove(action)  注册 / 移除取消回调，令牌已取消时不生效
// 令牌是复用的，Dispose 之后会被别人用 ToKen 取走，所以 Dispose 之后不要再保留或使用这个引用。
```

## 相关文档

- [协程锁](coroutine-lock.md)：让同一资源上的异步流程排队执行
- [Scene 与生命周期](scene-lifecycle.md)：Scene 的线程模型
- [定时器](timer.md)：`WaitAsync` 等等待 API
- [EventAwaiter](event-awaiter.md)：可取消的事件等待
- [对象池与内存](object-pool.md)：FTask 背后的对象池
