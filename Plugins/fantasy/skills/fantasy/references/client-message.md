<!-- 由 Docs/03-Networking/08-ClientMessage.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 客户端接收服务器推送

服务器主动发给客户端的消息（Gate 的 `session.Send`、Map 经 `terminus.SendToClient` 的推送），客户端有两种接收方式，可以只用一种，也可以同时用。需要统一打印所有收发消息的日志，见 [第 8 节](#8-统一监听所有收发消息)。本文对 .NET 客户端和 Unity 客户端都适用，两者的差别集中在 [第 5 节](#5-线程net-与-unity-的差别)。

客户端发出的请求不需要在这里处理：响应就是 `session.Call` 的返回值，见 [Session 与客户端通信](session.md)。服务器端的处理器见 [消息处理器](message-handler.md)。

## 1. 两种方式怎么选

| | `Message<T>` 处理器 | `session.On<T>` 监听 |
|---|---|---|
| 写法 | 一条消息写一个类，标 `[Message]` | 一行注册，传一个回调 |
| 生效范围 | 所有 Session，包括重连后的新 Session | 只在注册它的这个 Session 上 |
| 什么时候就位 | 程序集初始化后就一直在，连接建立前已就位 | 调用 `On` 之后 |
| 能否 `await` | 能，`Run` 返回 `FTask` | 不能，回调是同步的 |
| 注销 | 不能注销 | `session.Off<T>`，或 Session 释放时自动清空 |
| 适合 | 全局、长期存在的逻辑：踢下线、公告、数据同步 | 跟随某个界面或对象生命周期的临时监听 |

简单的判断：**不管哪个界面开着都要处理的，用 `Message<T>`；只有某个界面开着时才关心的，用 `session.On<T>`。**

## 2. `Message<T>` 处理器

继承 `Message<T>`，在类上标无参的 `[Message]`。不需要手动注册，源码生成器在编译时收集，处理器所在的程序集初始化之后就生效。

```csharp
using Fantasy.Network;
using Fantasy.Tasks;

[Message] // 客户端不区分 Scene，只能写无参的 [Message]
public sealed class G2C_KickHandler : Message<G2C_Kick>
{
    protected override async FTask Run(Session session, G2C_Kick message)
    {
        // 只拷需要的字段，不要保存 message 本身：Run 结束后它会回到对象池。
        var reason = message.Reason;
        await FTask.CompletedTask;
    }
}
```

规则：

- **必须直接继承 `Message<T>`**。中间加一层自己的抽象基类时，生成器认不出来，不报错，也不注册。
- **处理器实例是共享的**：每个处理器只创建一个实例，所有 Session 共用，不要在实例字段里存和某次消息相关的数据。
- **程序集要初始化**：.NET 客户端在入口里 `await new 程序集名_AssemblyInitializer().Initialize()`；Unity 在菜单 Fantasy → 程序集注册 里登记。
- **`Run` 抛异常只记日志**，连接不受影响。
- Unity 用的是 C# 9，命名空间要写成 `namespace Xxx { }` 的大括号形式。

## 3. `session.On<T>` 监听

不用写类，拿到 Session 之后直接注册回调：

```csharp
// 注册。泛型参数要写出来，编译器不能从方法名推断出消息类型。
session.On<G2C_Kick>(OnKick);

// 注销。传入和注册时同一个方法。
session.Off<G2C_Kick>(OnKick);

void OnKick(Session session, G2C_Kick message)
{
    // 只拷需要的字段，不要保存 message 本身：回调返回后它会回到对象池。
    var reason = message.Reason;
}
```

用 lambda 时，要把委托存进变量才能注销，直接写两遍 lambda 是两个不同的委托：

```csharp
Action<Session, G2C_Kick> onKick = (s, message) => Console.WriteLine(message.Reason);
session.On(onKick);   // 变量带类型，这里可以省略 <G2C_Kick>
session.Off(onKick);
```

规则：

- **回调是同步的**。回调返回后消息立刻回收，不要在回调里 `await` 之后再读 `message`；需要异步处理就先把字段拷出来，或者改用 `Message<T>`。
- **同一条消息可以注册多个回调**，按注册顺序调用。
- **回调抛异常只记日志**，连接不受影响；但同一条消息排在它后面的回调这一次不会被调用。
- **Session 释放时监听自动清空**，不注销也不会泄漏。Session 还活着、但监听它的对象先销毁了（比如关掉一个界面）时，要自己调用 `Off`。
- **重连得到的是新 Session，要重新注册**，见 [第 6 节](#6-断线重连)。
- **Session 释放之后再调用 `On` / `Off` 没有效果**，也不会抛异常。

### Unity：跟随界面的生命周期

```csharp
using Fantasy;
using UnityEngine;

namespace MyGame
{
    public sealed class MailPanel : MonoBehaviour
    {
        public Session Session; // 登录成功后由外部赋值

        private void OnEnable()
        {
            Session.On<G2C_NewMail>(OnNewMail);
        }

        private void OnDisable()
        {
            // 界面关闭时注销；Session 已经断开时调用也是安全的。
            Session.Off<G2C_NewMail>(OnNewMail);
        }

        private void OnNewMail(Session session, G2C_NewMail message)
        {
            // 在主线程执行，可以直接操作 GameObject。
            Debug.Log($"新邮件：{message.Title}");
        }
    }
}
```

### .NET：等待一条推送

```csharp
var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
Action<Session, G2C_Notice> onNotice = (s, message) => received.TrySetResult(message.Text);

session.On(onNotice);
try
{
    // 回调在 Session 的线程上执行，这里用 TaskCompletionSource 把结果带回调用方。
    var text = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
    Console.WriteLine(text);
}
finally
{
    session.Off(onNotice);
}
```

## 4. 两种方式同时存在

同一条消息既有 `Message<T>` 处理器、又有 `session.On<T>` 监听时，两边都会收到：

- **先执行处理器，处理器的 `Run` 完全结束后再通知监听者**（`Run` 抛异常时也会通知）。常见的分工是处理器更新数据，监听者刷新界面。
- **两边拿到的是同一个消息对象**，只反序列化一次，都执行完之后才回收。
- 处理器里 `await` 了多久，监听者就晚多久收到；等待期间 Session 已经释放的话，监听者不会被通知。

只注册了 `session.On<T>`、没有处理器时，收到消息立刻回调。

## 5. 线程：.NET 与 Unity 的差别

| | .NET 客户端 | Unity 客户端 |
|---|---|---|
| 处理器 `Run` 和监听回调在哪执行 | Session 自己的线程 | Unity 主线程 |
| `On` / `Off` 可以在哪调用 | 任意线程，返回后立即生效 | 只能在主线程 |
| 回调里更新界面 | 要自己切回 UI 线程 | 可以直接调用 `UnityEngine` 的 API |

**.NET 客户端**的回调不在界面线程上，和界面或入口逻辑交互要用线程安全的方式传递：`TaskCompletionSource`、`Channel`，或者 WPF 的 `Dispatcher.Invoke`、WinForms 的 `Control.Invoke`。

```csharp
[Message]
public sealed class G2C_ChatHandler : Message<G2C_Chat>
{
    // 交给业务代码的一种写法：放进 Channel 按顺序消费。只拷需要的字段，不要保存 message 本身。
    public static readonly Channel<string> Received = Channel.CreateUnbounded<string>();

    protected override async FTask Run(Session session, G2C_Chat message)
    {
        Received.Writer.TryWrite(message.Text);
        await FTask.CompletedTask;
    }
}
```

.NET 客户端里 `Off` 返回时，正在执行中的那一次回调不会被打断。

**Unity 客户端**在其他线程调用 `On` / `Off`，编辑器和 Development Build 里会抛 `InvalidOperationException`，正式包里不检查但同样不安全。

## 6. 断线重连

重连是重新 `Session.Connect`，得到一个新的 Session。`Message<T>` 处理器对新 Session 自动生效；`session.On<T>` 的监听留在旧 Session 上，随它一起清空，要在新 Session 上重新注册。把注册写进一个方法，连接和重连都调用它：

```csharp
private async Task ConnectAsync()
{
    _session = await Session.Connect("127.0.0.1:20000", NetworkProtocolType.TCP);
    // 连接返回后立刻注册，再做其他事情。
    _session.On<G2C_NewMail>(OnNewMail);
    _session.On<G2C_Notice>(OnNotice);
    _session.Disconnected += OnDisconnected;
}

private void OnDisconnected(Session session, SessionDisconnectReason reason)
{
    if (reason != SessionDisconnectReason.Local)
    {
        _ = ConnectAsync(); // 实际项目里要处理连接失败和重试间隔
    }
}
```

**.NET 客户端的注册时机**：`Session.Connect` 返回时 Session 的线程已经在收包了，在调用 `On` 之前到达的推送不会补发给监听者。一连上就可能收到的消息，用 `Message<T>` 处理器接收。Unity 客户端是单线程的，在 `Connect` 返回后同步注册就不会漏。

## 7. 没有人处理的消息

客户端认识一条协议，却既没有 `Message<T>` 处理器、也没有 `session.On<T>` 监听时，记一条警告并丢弃这条消息，**连接不会断开**：

```
Found Unhandled Message: MyGame.G2C_Kick，既没有 Message<T> 处理器，也没有 Session.On 监听。
```

完全不认识的协议号直接忽略，没有日志。

这一点和服务器不同：服务器上缺处理器会断开连接，见 [消息处理器](message-handler.md#6-错误码与异常)。

## 8. 统一监听所有收发消息

要在一个地方打印所有消息的收发日志时，订阅 `Session` 上的两个静态事件。它们对所有 Session 生效，重连之后不用重新订阅：

```csharp
Session.MessageSending  += OnMessageSending;
Session.MessageReceived += OnMessageReceived;

static void OnMessageSending(Session session, IMessage message)
{
    Log.Debug($"[Send] {message.GetType().Name}");
}

static void OnMessageReceived(Session session, IMessage message)
{
    Log.Debug($"[Recv] {message.GetType().Name}");
}
```

| 事件 | 什么时候触发 |
|---|---|
| `Session.MessageSending` | `Send` 和 `Call` 把消息交给网络层之前 |
| `Session.MessageReceived` | 收到推送或 `Call` 的响应，反序列化之后、交给处理器 / 监听者 / `Call` 的等待方之前 |

规则：

- **不订阅就没有开销**：每条消息只多一次判空，没有分配，也不会为了它多反序列化一次。正式包里不订阅即可，比如把订阅放在 `#if DEBUG` 或 `UNITY_EDITOR || DEVELOPMENT_BUILD` 里。
- **只用来观察**，不要在回调里修改或保存 `message`：回调返回后它会继续发送或交给处理器，之后回到对象池。
- **没有人处理的推送不触发 `MessageReceived`**：这类消息不会被反序列化，只有 [第 7 节](#7-没有人处理的消息) 的警告。心跳和握手也不触发。
- **回调抛异常只记日志**，消息照常收发。
- **线程**：Unity 客户端在主线程回调；.NET 客户端在 Session 的线程回调，不会切回调用 `Send` / `Call` 的线程，订阅和取消订阅可以在任意线程。
- **事件是静态的，不会随 Session 释放而清空**，不再需要时自己 `-=`。Unity 关闭了 Domain Reload 时，上一次 Play 的订阅会留到下一次。

## 9. 常见问题

| 现象 | 原因 |
|------|------|
| 日志里有 `Found Unhandled Message` | 处理器没标 `[Message]`、继承了中间基类、所在程序集没初始化；或者 `session.On` 还没调用、注册在了旧 Session 上 |
| 收不到推送，也没有任何日志 | 客户端不认识这个协议号：两端的协议不是同一次导出的 |
| 重连之后 `session.On` 的回调不再触发 | 监听留在旧 Session 上，要在新 Session 上重新注册 |
| `Off` 之后回调还在触发 | 传给 `Off` 的不是注册时的那个委托，常见于直接写了两遍 lambda |
| 回调里读到的字段是空的或别的消息的内容 | 在回调返回之后还在用 `message`（保存了引用，或 `await` 之后才读），它已经被回收复用 |
| .NET 客户端在回调里更新界面时报跨线程错误 | 回调在 Session 的线程上，要切回 UI 线程 |
| Unity 里调用 `On` 抛 `InvalidOperationException` | 不在主线程上调用 |

## 相关文档

- [Session 与客户端通信](session.md)：连接、`Send` / `Call`、断线事件
- [消息处理器](message-handler.md)：服务器端的处理器
- [网络协议定义](protocol.md) / [协议导出工具](protocol-export.md)
- [启动 .NET 客户端](startup-dotnet-client.md) / [启动 Unity 客户端](startup-unity.md)
