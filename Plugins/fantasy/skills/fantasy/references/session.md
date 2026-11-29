<!-- 由 Docs/03-Networking/03-Session.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# Session 与客户端通信

Session 代表一条网络连接，客户端和服务器之间的每条消息都经过它。两端的 Session 是**两个不同的类**：

- **服务器端 `Fantasy.Network.Session`**：客户端连上对外的 Scene（比如 Gate）时由框架创建。消息处理器的第一个参数就是它，用来回包、推送、挂组件。其他服务器连进来时，接收方同样会为那条连接创建一个服务器端 Session，这时它代表的是另一台服务器。
- **客户端 `Fantasy.Session`**：客户端调用 `Session.Connect` 主动创建，可以 `Send` 单向消息、`Call` 请求并等待响应，自带心跳和断线事件。

服务器之间通信不直接用 Session，见 [服务器间通信](inner-messaging.md)。

## 1. 选择协议

服务器对外用什么协议，由 `Fantasy.jsonc` 里 Scene 的 `outer` 决定。只有写了 `outer` 的 Scene 才对客户端开放，一般只有 Gate：

```jsonc
"scenes": [
  // protocol 可选 "TCP"（最常用）、"KCP"（可靠 UDP，延迟低，适合动作游戏）、"WebSocket"（WebGL、小游戏、浏览器）、
  // "HTTP"（ASP.NET Core 服务，不产生 Session，见 HTTP 服务一文）。区分大小写。
  { "id": 1, "world": 1, "type": "Gate", "innerPort": 10001, "outer": { "protocol": "TCP", "port": 20000 } },
  // 不写 outer 只在内网通信。innerPort 始终是 TCP，只用于服务器之间。
  { "id": 2, "world": 1, "type": "Map", "innerPort": 10002 }
]
```

客户端连接时传的协议必须和服务器一致，用 TCP 去连 KCP 端口是连不上的：

```csharp
// 客户端只有 TCP、KCP、WebSocket，传其他值抛 NotSupportedException。HTTP 接口用 HttpClient 等常规方式访问。
// 地址可以写 "127.0.0.1:20000"、"[::1]:20000"、"game.example.com:20000"。
// WebSocket 默认按 ws:// 连接，经 Nginx 等反向代理做 TLS 时可以写完整地址 "wss://game.example.com/ws"。
var session = await Session.Connect("127.0.0.1:20000", NetworkProtocolType.TCP);
```

## 2. 服务器端 Session

服务器不用主动去找 Session，消息处理器的 `Run` 会把它传进来：

```csharp
[Message("Gate")]
public sealed class C2G_LoginRequestHandler : MessageRPC<C2G_LoginRequest, G2C_LoginResponse>
{
    protected override async FTask Run(Session session, C2G_LoginRequest request, G2C_LoginResponse response, Action reply)
    {
        // 常用成员：Scene（所属 Scene）、PeerId（唯一 Id）、RemoteEndPoint（客户端地址）、
        // LastReceiveTime（最后收到数据的时间）、IsDisposed。session.Dispose() 主动断开。
        Log.Debug($"{session.RemoteEndPoint} 登录：{request.Account}");

        // 按连接保存的状态放在 Session 的组件上，随 Session 断开自动销毁，不要自己用全局字典存。
        session.GetOrAddComponent<SessionPlayer>().Account = request.Account;

        response.PlayerId = 1; // 给 response 赋值，Run 结束后框架自动回复

        // 推送：对 Session 调用 Send。
        // 消息用 Create() 从对象池取，发送后框架自动归还，所以 Send 之后不要再读写它，每次发送都 Create 一个新的。
        // Session 已断开时 Send 直接丢弃消息，不抛异常。
        session.Send(G2C_Kick.Create());

        // Session 只能在所属 Scene 的线程上用（消息处理器、定时器、实体系统都在这条线程上），不要交给 Task.Run 等其他线程。
        await FTask.CompletedTask;
    }
}
```

同一个消息对象要发给多个 Session（广播）时，用 `Create(false)` 关掉自动归还，发完自己 `Dispose()`：

```csharp
var message = G2C_Kick.Create(false);
try
{
    foreach (var session in sessions) session.Send(message);
}
finally
{
    message.Dispose(); // 忘了不会出错，只是不回对象池；Dispose 之后不要再发送它
}
```

要给某个玩家推送，就要先拿到他的 Session：登录时把 Session 记到你自己的管理组件里（比如挂在 Gate Scene 上的玩家表），在下面的断线处理里移除。已经进入 Map 的玩家，用漫游的 `Terminus.SendToClient` 推送，见 [漫游与传送](roaming.md)。

> **注意**：WebSocket 连接的 `RemoteEndPoint` 依次取请求头 `X-Real-IP`、`X-Forwarded-For` 的第一个地址、`CF-Connecting-IP`，都没有才用 Socket 的对端地址。这些头客户端自己能伪造，前面没有反向代理时，不要拿它做封禁、限流等安全判断。TCP / KCP 始终是 Socket 的对端地址。

### 断线处理

服务器端 Session **没有断线事件**。连接因为任何原因结束（客户端断开、网络错误、空闲超时、收到无法解析的包、服务器调用 `Dispose()`），都会走 `Session.Dispose()`，它最先销毁 Session 上的组件。所以要在断线时做事，就给 Session 挂一个组件，在它的 `DestroySystem` 里写：

```csharp
public sealed class SessionPlayer : Entity
{
    public string Account;
}

[Entity("Gate")]
public sealed class SessionPlayerDestroySystem : DestroySystem<SessionPlayer>
{
    // Session.Dispose() 的顺序：
    //   1. 销毁 Session 上的组件，执行到这里。这时 Session.Scene、RemoteEndPoint 都还能用，但连接正在关闭，Send 会被丢弃
    //   2. 通知漫游：调用过 BindRoaming 的，按 keepAliveMs 立即关闭路由，或者保留一段时间等客户端重连
    //   3. 关闭底层连接，清空 Scene、PeerId、RemoteEndPoint
    protected override void Destroy(SessionPlayer self)
    {
        var session = self.GetHost<Session>();
        Log.Info($"{self.Account} 下线，地址 {session?.RemoteEndPoint}");
        self.Account = null; // 组件默认从对象池创建，清掉字段
    }
}
```

## 3. 心跳与空闲超时

心跳由**客户端发送**、**服务器检测**。任何数据（不只是心跳）都会刷新“最后收到时间”，所以一直在通信的连接不发心跳也不会断。

```text
客户端 ──每 heartbeatInterval 发一次 Ping──▶ 服务器（自动回复）
服务器：每 idleInterval 检查一次，超过 idleTimeout 没收到任何数据的连接直接断开
客户端：超过 heartbeatTimeout 没收到服务器任何数据，以 HeartbeatTimeout 原因断开
```

```jsonc
// 服务器：Fantasy.jsonc 顶层，不写时用默认值。只对外网连接生效，服务器之间的连接不检测。
// 任一项 ≤ 0 时不检测。因为按间隔检查，实际断开时间在 idleTimeout 到 idleTimeout + idleInterval 之间。
"session": { "idleTimeout": 8000, "idleInterval": 5000 }
```

```csharp
// 客户端：Connect 的参数，单位毫秒
var session = await Session.Connect(
    "127.0.0.1:20000", NetworkProtocolType.TCP,
    connectTimeout: 5000,
    heartbeatInterval: 2000,  // ≤ 0 时不发心跳。必须明显小于服务器的 idleTimeout，否则空闲的客户端会被断开
    heartbeatTimeout: 8000);  // ≤ 0 时不检测
```

默认值已经满足这个关系。调小服务器的 `idleTimeout` 时，记得同步调小客户端的心跳间隔；客户端连上几秒就被断开，一般就是这个原因。

## 4. 客户端 Session

客户端要先启动 `Client` 并初始化程序集才能连接，写法见 [启动 .NET 客户端](startup-dotnet-client.md) 和 [启动 Unity 客户端](startup-unity.md)。

```csharp
Session session;
try
{
    // Client 没启动或正在关闭时抛 ObjectDisposedException；连接失败、超时也抛异常。
    session = await Session.Connect("127.0.0.1:20000", NetworkProtocolType.TCP);
}
catch (Exception e)
{
    Console.WriteLine($"连接失败：{e.Message}");
    return;
}

// 单向消息，没有回复
session.Send(C2G_Kick.Create());

// 请求：Call 返回 IResponse，要转成具体类型。用生成的扩展方法 session.C2G_LoginRequest(...) 可以省掉转换，
// 见“协议导出工具”一文。响应用完 Dispose 归还对象池。
using var response = (G2C_LoginResponse)await session.Call(C2G_LoginRequest.Create());

// RPC 失败不抛异常，看 ErrorCode。服务器处理器抛异常时是 100000002（服务器端的 FrameworkErrorCode.ErrRpcFail），
// 客户端包里没有这个常量，按数值判断。
if (response.ErrorCode != 0) return;

// Call 没有超时参数，需要时把调用写进一个 async Task 方法，再对它 WaitAsync(TimeSpan)（Demo 就是这样做的）。
// Call 一直不返回的常见原因：
//   服务器处理器卡在某个永远不完成的 await 上；
//   两端协议不是同一次导出的，服务器不认识的协议号会被直接忽略，不回任何东西；
//   协议发到了没有对应处理器的 Scene，服务器记一条 Found Unhandled Message 并断开这个 Session，等待中的 Call 以异常结束。
```

**线程（.NET 客户端）**：每个 Session 有自己的一条线程。`Send` / `Call` 可以在任意线程调用，`Call` 的结果回到调用 `Call` 时的同步上下文上。服务器推来的消息由消息处理器接收，运行在 **Session 自己的线程**上，要和界面或入口逻辑交互时，用线程安全的方式传递（Demo 里用 `TaskCompletionSource` 和 `Channel`）：

```csharp
[Message] // 客户端不区分 Scene，不带参数
public sealed class G2C_KickHandler : Message<G2C_Kick>
{
    protected override async FTask Run(Session session, G2C_Kick message)
    {
        Console.WriteLine($"被踢下线：{message.Reason}");
        await FTask.CompletedTask;
    }
}
```

### 断线与关闭

```csharp
// 断开时触发一次，这时 Session 已经释放（IsDisposed 为 true）。
// 回调在调用 Session.Connect 时的同步上下文上执行，没有同步上下文时在 Client 线程上执行。
// 触发后订阅列表清空，断开之后才订阅不会再收到；回调里的异常只记日志。
session.Disconnected += (s, reason) =>
{
    if (reason != SessionDisconnectReason.Local)
    {
        // 不是自己断开的，可以重连：重新 Session.Connect 得到一个新的 Session。
        // 旧 Session 上订阅的事件、等待中的 Call 不会转移过去，要重新订阅。
    }
};

session.Dispose();           // 断开一个。.NET 客户端是异步投递的，返回时 IsDisposed 可能还是 false，要确认就等 Disconnected
await Session.CloseAll();    // 断开所有
```

| `SessionDisconnectReason` | 含义 |
|------|------|
| `Local` | 自己断开：调用了 `Dispose`、`CloseAll`，或者关闭了 `Client` |
| `RemoteClosed` | 服务器关闭了连接 |
| `NetworkError` | 网络错误：连接被重置、收发失败等 |
| `ProtocolError` | 收到无法解析或处理的数据，本地强制断开 |
| `HeartbeatTimeout` | 超过 `heartbeatTimeout` 没收到服务器的任何数据 |

服务器因空闲超时断开客户端时，客户端看到的一般是 `RemoteClosed` 或 `NetworkError`，取决于协议和断开方式。

## 5. Unity 客户端的差异

Unity 的 Session 由 .NET 客户端改写而来，`Connect` 的参数、`Send` / `Call`、`Disconnected`、断开原因、生成的扩展方法都一样，上面的写法可以直接用。不同的是：

- **所有调用都在主线程**：没有每个 Session 一条线程，`Connect`、`Send`、`Call`、`Dispose`、`CloseAll` 只能在主线程调用，回调和消息处理器也都在主线程上执行。
- `Session.CloseAll()` 是同步方法，不能 `await`。
- 多一个 `Session.All`，列出当前所有 Session，供 Inspector 显示。

## 相关文档

- [协议导出工具](protocol-export.md)：生成的扩展方法
- [消息处理器](message-handler.md)
- [Entity 实体与组件](entity.md)：Session 组件
- [漫游与传送](roaming.md)
- [HTTP 服务](http.md)
