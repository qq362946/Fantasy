<!-- 由 Docs/03-Networking/04-MessageHandler.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 消息处理器

消息处理器是收到一条网络消息后执行业务逻辑的类。写一个处理器只要两步：按消息种类**继承一个基类**，在类上**标 `[Message]`**。不需要手动注册，源码生成器在编译时收集所有处理器，收到消息时按协议号直接调用，没有反射。

框架负责：把消息反序列化后交给你的 `Run`；RPC 处理器自动创建响应对象、`Run` 结束后自动回复；`Run` 结束后把消息归还对象池。

## 1. 选基类

基类按协议的接口选（接口写在 `.proto` 里，见 [网络协议定义](protocol.md)）。所有基类和 `[Message]` 都在命名空间 `Fantasy.Network`。

| 基类 | 处理的协议 | `Run` 的参数 |
|------|-----------|-------------|
| `Message<T>` | `IMessage`：客户端发来的单向消息 | `(Session session, T message)` |
| `MessageRPC<TRequest, TResponse>` | `IRequest`：客户端发来的请求 | `(Session session, TRequest request, TResponse response, Action reply)` |
| `Peer<TEntity, TMessage>` | `IPeerMessage`：服务器之间的单向消息 | `(TEntity entity, TMessage message)` |
| `PeerRPC<TEntity, TRequest, TResponse>` | `IPeerRequest`：服务器之间的请求 | `(TEntity entity, TRequest request, TResponse response, Action reply)` |
| `Roaming<TEntity, TMessage>` | `IRoamingMessage`：漫游单向消息，写在目标 Scene 上 | `(TEntity entity, TMessage message)` |
| `RoamingRPC<TEntity, TRequest, TResponse>` | `IRoamingRequest`：漫游请求，写在目标 Scene 上 | `(TEntity entity, TRequest request, TResponse response, Action reply)` |
| `Message<T>`（客户端） | 服务器推给客户端的 `IMessage` | `(Session session, T message)` |

所有处理器都要注意：

- **必须直接继承上表的基类**。中间加一层自己的抽象基类（`MyHandler<T> : Message<T>`）时，生成器认不出来，**不报错，也不注册**。要共享逻辑就写静态方法或组件。
- **处理器实例是共享的**：每个处理器只创建一个实例，所有连接、所有请求共用，不要在实例字段里存请求相关的数据。按连接的状态挂到 `Session` 组件上，按 Scene 的状态挂到 `Scene` 组件上。
- **不要保存 `message`、`request`、`response` 的引用**：`Run` 结束后它们会回到对象池，要留着用就把字段拷出来。
- **`Run` 在所属 Scene 的线程上执行**，访问本 Scene 的数据不用加锁。`await` 期间 Scene 会继续处理其他消息。不要用 `Thread.Sleep`、`.Result` 这类阻塞调用，会卡住整个 Scene。

## 2. `[Message]`

```csharp
[Message("Gate")]      // 只在 type 为 Gate 的 Scene 上注册（Fantasy.jsonc 里 Scene 的 type，区分大小写）
[Message("Gate,Map")]  // 多种 Scene，逗号分隔
[Message]              // 所有 Scene；客户端只能这样写，因为客户端不区分 Scene
```

同一种 Scene 有多个实例时（比如两个 Map），每个实例都会注册。

`[Message]` 决定**哪些 Scene 处理这条协议**，`.proto` 文件头的 `option (NetworkProtocol)` 决定**哪些 Scene 认识这条协议**，两者要对得上：

- 外网协议：写在处理它的 Scene 下，比如 `Gate.proto` 里的协议由 `[Message("Gate")]` 处理。
- 内网请求：发起方要能解析响应，所以协议归属写两边（`"Gate,Map"`），处理器只标处理方（`[Message("Map")]`）。
- 漫游协议：协议和处理器都标目标 Scene（`[Message("Map")]`）。Gate 只负责原样转发，不需要处理器。

## 3. 外网消息：`Message` 与 `MessageRPC`

```csharp
using Fantasy.Network;
using Fantasy.Tasks;

// 客户端发来的单向消息，没有回复。
[Message("Gate")]
public sealed class C2G_ChatHandler : Message<C2G_Chat>
{
    protected override async FTask Run(Session session, C2G_Chat message)
    {
        // 这里抛异常只记日志，不断开连接，客户端也收不到任何通知（单向消息本来就没有回包）。
        Log.Debug($"{session.RemoteEndPoint}：{message.Text}");
        await FTask.CompletedTask;
    }
}

// 客户端用 Call 发来的请求。
[Message("Gate")]
public sealed class C2G_LoginRequestHandler : MessageRPC<C2G_LoginRequest, G2C_LoginResponse>
{
    protected override async FTask Run(Session session, C2G_LoginRequest request, G2C_LoginResponse response, Action reply)
    {
        // response 由框架从对象池创建，填好字段即可，Run 结束后自动发回，不用自己 Send。
        if (string.IsNullOrEmpty(request.Account))
        {
            response.ErrorCode = 1; // 业务失败用 ErrorCode 表达，不要抛异常
            return;
        }

        response.PlayerId = 1;
        session.Send(G2C_Kick.Create()); // 需要推送就直接 Send，不用先调用 reply()

        // 不需要手动调用 reply()：Run 结束时框架会自动执行它，把 response 发回去。一般情况都这样写就够了。
        //
        // 只有想让客户端在 Run 结束之前就拿到回复时，才提前手动调用，比如后面还有耗时的 await：
        //     reply();
        //     await session.Scene.TimerScheduler.WaitAsync(1000);
        // 手动调用时注意：
        //   只有第一次调用有效，Run 结束时不会再发第二次；
        //   调用之后不要再改 response，它已经发出并会被回收复用；
        //   只能在本次 Run 里用（await 之后也可以），不要存到字段或闭包里等 Run 结束后再调，它是池化对象，会被其他请求复用。
        //
        // Run 抛异常时：记录日志；还没回复的话 ErrorCode 设为 ErrRpcFail 照常发回，客户端不用一直等。
        // 已经 reply() 过的，之后的异常只记日志，不改已发出的结果。
        await FTask.CompletedTask;
    }
}
```

推送在任何能拿到 `Session` 的地方都能做（处理器、组件、定时器回调），见 [Session 与客户端通信](session.md)。

## 4. 内网消息：`Peer` 与 `PeerRPC`

服务器之间用 `scene.PeerMessenger` 发送的消息，发送端写法见 [服务器间通信](inner-messaging.md)。内网处理器多一个 **`TEntity`** 参数：消息是发给目标 Scene 上某个实体的，框架按 PeerId 找到这个实体交给你。发给 Scene 本身（比如 `Config.Server.GetSceneBySceneType("Map")[0].PeerId`）时，`TEntity` 写 `Scene`。

```csharp
[Message("Map")]
public sealed class G2M_NoticeHandler : Peer<Scene, G2M_Notice>
{
    protected override async FTask Run(Scene scene, G2M_Notice message)
    {
        // Run 结束后（抛异常也一样）框架自动回一个空回执，所以发送端的 await Send 会等到这里处理完。
        // 基类不捕获这里的异常，发送端照样收到成功的回执。需要容错就自己 try/catch。
        await FTask.CompletedTask;
    }
}

[Message("Map")]
public sealed class G2M_EnterMapHandler : PeerRPC<Scene, G2M_EnterMapRequest, M2G_EnterMapResponse>
{
    protected override async FTask Run(Scene scene, G2M_EnterMapRequest request, M2G_EnterMapResponse response, Action reply)
    {
        // response、reply、异常的规则和 MessageRPC 完全一样
        response.MapId = scene.SceneConfigId;
        await FTask.CompletedTask;
    }
}
```

消息没有走到处理器的几种情况：

- **找不到目标实体**（PeerId 写错或实体已销毁）：框架直接回 `ErrNotFoundPeer`，处理器不调用。
- **目标 Scene 不认识这个协议号**（协议归属没写这个 Scene）：消息直接忽略，不回任何东西，发送端等到 20 秒超时。
- **`TEntity` 和实际实体类型不符**：调用 `Run` 之前抛 `InvalidCastException`（`... Address type conversion error ...`），不回执也不回响应，发送端同样等到 20 秒超时。

## 5. 漫游消息：`Roaming` 与 `RoamingRPC`

漫游消息由客户端发给 Gate，Gate 不解析，按路由原样转给目标 Scene 上的 **Terminus**，处理器写在目标 Scene 上。路由的打开、传送见 [漫游与传送](roaming.md)。

```csharp
using Fantasy.Roaming;

// TEntity：Terminus 没有绑定实体时写 Terminus；用 terminus.BindEntity(entity, ...) 绑定后写那个实体的类型。
// 写错时报 "Roaming type conversion error"。
[Message("Map")]
public sealed class C2M_MoveHandler : Roaming<Terminus, C2M_Move>
{
    protected override async FTask Run(Terminus terminus, C2M_Move message)
    {
        // 漫游单向消息不回执，找不到目标时直接丢弃。基类不捕获异常。
        // 要告诉客户端什么，就经 Gate 推送回去：
        terminus.SendToClient(M2C_MoveResult.Create());
        await FTask.CompletedTask;
    }
}

[Message("Map")]
public sealed class C2M_TransferHandler : RoamingRPC<Terminus, C2M_TransferRequest, M2C_TransferResponse>
{
    protected override async FTask Run(Terminus terminus, C2M_TransferRequest request, M2C_TransferResponse response, Action reply)
    {
        // 响应经 Gate 原样转回客户端。response、reply、异常的规则和 MessageRPC 一样。
        var target = Config.Server.GetSceneBySceneType("Map").First(x => x.Id != terminus.Scene.SceneConfigId);
        response.ErrorCode = await terminus.Transfer(target.PeerId); // 把 Terminus 传送到另一个 Map
    }
}
```

漫游请求在到达处理器之前就失败时，框架会替目标端回一个带错误码的响应：连接还没有调用过 `session.BindRoaming` 时是 `ErrRoamingNoRoute`，目标 Scene 上找不到 Terminus 时是 `ErrNotFoundPeer`。

## 6. 客户端推送处理器

客户端只有 `Message<T>` 一个基类，用来接收服务器推来的消息，包括 Gate 的 `session.Send` 和 Map 经 `terminus.SendToClient` 的推送。客户端的请求不需要处理器，响应就是 `session.Call` 的返回值。

```csharp
[Message] // 客户端只能写无参的 [Message]
public sealed class G2C_KickHandler : Message<G2C_Kick>
{
    // 交给业务代码的一种写法：放进 Channel 按顺序消费。只拷需要的字段，不要保存 message 本身
    public static readonly Channel<string> Received = Channel.CreateUnbounded<string>();

    protected override async FTask Run(Session session, G2C_Kick message)
    {
        Received.Writer.TryWrite(message.Reason);
        await FTask.CompletedTask;
    }
}
```

- **.NET 客户端**：处理器运行在 Session 自己的线程上，和界面或入口逻辑交互要用线程安全的方式传递（如上面的 `Channel`，或 `TaskCompletionSource`）。
- **Unity 客户端**：写法一样，处理器在主线程上执行，可以直接调用 `UnityEngine` 的 API。Unity 用的是 C# 9，命名空间要写成 `namespace Xxx { }` 的大括号形式。

## 7. 错误码与异常

框架错误码定义在服务器端的 `FrameworkErrorCode`（命名空间 `Fantasy`）。客户端包里没有这个类，需要时按数值自己定义常量：

| 常量 | 值 | 含义 |
|------|----|------|
| `ErrRpcFail` | `100000002` | 处理器 `Run` 抛了异常且还没回复，异常详情只在服务器日志里 |
| `ErrNotFoundPeer` | `100000003` | 目标 Scene 上找不到要投递的实体或 Terminus |
| `ErrPeerRpcFail` | `100000004` | 内网请求失败，比如替客户端转发的漫游请求没拿到响应 |
| `ErrRoamingNotReady` | `100000005` | 漫游路由还在建立中 |
| `ErrRoamingClosed` | `100000007` | 漫游上下文、Terminus 或调度器已关闭 |
| `ErrRoamingNoRoute` | `100000008` | 这个漫游类型没有路由 |
| `ErrRoamingRouteBroken` | `100000009` | 路由已损坏（目标 Terminus 关闭或连接断开），要重新 `OpenRoute` |
| `ErrRoamingVersionMismatch` | `100000010` | 路由版本已过期，或路由不在可迁移的状态 |
| `ErrRoamingMigrateFailed` | `100000011` | 传送失败 |

业务错误码直接给 `response.ErrorCode` 赋值，建议和框架错误码分开取值（比如都小于 `100000000`），客户端就能区分“业务拒绝”和“框架故障”。`ErrRpcFail` 只告诉对方出错了，要让客户端知道具体原因，就在 `Run` 里自己 `try/catch` 并设置业务错误码。

| 处理器 | `Run` 抛异常时 | 对方看到什么 |
|--------|---------------|-------------|
| `Message<T>` | 记日志 | 什么都没有，连接不受影响 |
| `MessageRPC` / `PeerRPC` / `RoamingRPC` | 记日志；还没回复的设为 `ErrRpcFail` | 带错误码的响应 |
| `Peer` | 基类不捕获 | 照样收到成功的回执 |
| `Roaming` | 基类不捕获 | 什么都没有 |

处理器里发起内网调用时的失败（超时、连接断开等），见 [服务器间通信](inner-messaging.md)。这些异常在 RPC 处理器里没被捕获的话，最终也会变成给上游的 `ErrRpcFail`。

> **注意：缺处理器会断开连接。**Scene 认识一条协议（协议归属写了这个 Scene），却没有对应的处理器时，会抛出 `Found Unhandled Message: 协议全名`，并**关闭这个连接**。完全不认识的协议号则直接忽略。客户端的行为一样。内网也是如此，而且断开的是**两个 Scene 之间的内网连接**，影响远大于断开一个客户端。所以新增一条客户端会发的协议时，要同时写好服务器的处理器；新增一条服务器会推送的协议时，要在客户端写好 `Message<T>` 处理器。看到这条日志时，按顺序检查：类上有没有标 `[Message]`，Scene 名字和 `type` 是否完全一致，是不是直接继承了基类，处理器所在的程序集有没有初始化。

## 相关文档

- [网络协议定义](protocol.md) / [协议导出工具](protocol-export.md)
- [Session 与客户端通信](session.md)
- [服务器间通信（PeerMessenger）](inner-messaging.md)
- [漫游与传送](roaming.md)
- [Scene 与生命周期](scene-lifecycle.md)
