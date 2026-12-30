<!-- 由 Docs/03-Networking/06-Roaming.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 漫游与传送

客户端只连 Gate，但大部分玩法逻辑跑在 Map、Chat 这些不对外开放的 Scene 上。**漫游**就是为这种结构准备的消息路由：客户端发给 Map 的消息先到 Gate，Gate 不解析，按路由原样转给 Map，Map 的回复和推送也经 Gate 原路回到客户端。玩家可以从一个 Map **传送**到另一个 Map：传送期间 Gate 先把客户端的消息排队，完成后按顺序送到新 Map。**客户端完全感知不到漫游和传送**，照常收发消息就行。

```text
                 ┌────────────── Gate ──────────────┐         ┌─── Map 2 ───┐
客户端 ─C2M_xxx─▶ │ Session → RoamingContext(玩家)   │ ─转发─▶ │  Terminus   │
       ◀─M2C_xxx─ │ 路由：MapRoamingType  → Map 2     │ ◀─推送─ │  └ 玩家实体  │
                 │       ChatRoamingType → Chat 3    │         └─────────────┘
                 └──────────────────────────────────┘               │ 传送
                                                              ┌─── Map 4 ───┐
                                                              │  Terminus   │
                                                              └─────────────┘
```

- **roamingId**：玩家的稳定身份，比如账号 Id，不能为 0。断线重连、换 Gate 登录都靠它找回原来的路由，所以不要用每次连接都会变的值。
- **roamingType**：路由的类型，比如 `MapRoamingType`、`ChatRoamingType`，在 `RoamingType.conf` 里定义。每条漫游协议声明自己走哪种。
- **RoamingContext**：在 Gate 上，一个玩家一个，每种 roamingType 一条路由。
- **Terminus**：在目标 Scene 上，是玩家在那里的“落脚点”，负责接收漫游消息、给客户端推送、执行传送。同一个 Scene 上一个 roamingId 只有一个。

类型都在命名空间 `Fantasy.Roaming`，处理器基类在 `Fantasy.Network`。可运行的示例见 `Demo/DotNet` 的例子 6–10。

## 1. 定义协议

漫游类型写在协议目录的 `RoamingType.conf` 里，漫游协议写在 Outer 里，协议写法见 [网络协议定义](protocol.md#5-漫游类型roamingtypeconf)：

```protobuf
// 协议归属写目标 Scene。Gate 只负责转发，不需要认识这些协议。
option (NetworkProtocol) = "Map";

// 最后一个参数是走哪种路由（RoamingType.conf 里的 name）
message C2M_TestRoamingMessage // IRoamingMessage,MapRoamingType
{
}
message C2M_TestRoamingRequest // IRoamingRequest,M2C_TestRoamingResponse,MapRoamingType
{
	string Tag = 1;
}
message M2C_TestRoamingResponse // IRoamingResponse
{
	string Tag = 1;
}

// Map 推给客户端的是普通 IMessage，但它在 Map 上序列化，所以要放在 Map 的协议里。
message M2C_TestRoamingPushMessage // IMessage
{
	string Tag = 1;
}
```

业务代码里用导出生成的常量 `RoamingType.MapRoamingType`，不要写死数字。

## 2. Gate：打开路由

登录成功后，由 Gate 绑定漫游上下文、打开路由：

```csharp
[Message("Gate")]
public sealed class C2G_LoginRequestHandler : MessageRPC<C2G_LoginRequest, G2C_LoginResponse>
{
    protected override async FTask Run(Session session, C2G_LoginRequest request, G2C_LoginResponse response, Action reply)
    {
        // 首次登录和断线重连都调用 BindRoaming：这个 roamingId 已有上下文就返回原来的（路由全部保留），没有就新建。
        // keepAliveMs：Session 断开后上下文保留多久，默认 180 秒；≤ 0 表示一断开就关闭上下文和目标端的全部 Terminus。
        // 一个 Session 同时只绑定一个 roamingId，改绑另一个时原来的上下文会关闭。
        // roamingId 为 0 抛 ArgumentOutOfRangeException；Session 已释放或 Scene 正在关闭时抛 ObjectDisposedException。
        var context = await session.BindRoaming(request.AccountId, keepAliveMs: 180_000);

        // 打开到 Map 的路由，目标端新建一个 Terminus。返回 0 表示成功，其他是错误码。
        //   已经打开时直接返回成功；同一 roamingType 上一次 OpenRoute 还没返回时再调用，返回 ErrRoamingNotReady。
        //   对损坏的路由再调用，会丢弃旧路由重新打开。
        // 第三个参数可选，会交给目标端的 TerminusLifecycle.OnCreate：
        //   byte[]：原样传过去；
        //   Entity：复制一份带过去，实体类型要标 [EntitySerialize(MemoryPack = true)]，
        //           目标端用 Entity.Deserialize<T>(terminus.Scene, args) 还原。
        var mapPeerId = Config.Server.GetSceneBySceneType("Map")[0].PeerId;
        response.ErrorCode = await context.OpenRoute(RoamingType.MapRoamingType, mapPeerId, Encoding.UTF8.GetBytes("hero"));

        // 等 OpenRoute 返回再回复客户端登录成功，否则客户端紧接着发的漫游请求会收到 ErrRoamingNotReady。
    }
}

// 在别的地方拿上下文：session.Scene.RoamingScheduler.TryGet(roamingId, out var context)，或者用同一个 roamingId 再 BindRoaming。
// 其他成员：
//   context.HasRoute(type)    路由是否可用（损坏的返回 false）
//   context.CloseRoute(type)  关闭路由，销毁目标端的 Terminus
//   context.CloseAsync()      关闭上下文和全部路由，等目标端确认；Close() / Dispose() 不等
//   context.IsOnline          是否有 Session 连着；离线保活期间 context.Session 为 null
```

### 断线重连与顶号

| 场景 | 框架的行为 | 回调 |
|------|-----------|------|
| Session 断开，`keepAliveMs > 0` | 进入保活期：路由照常有效，推给客户端的消息丢弃，不通知目标端。超时后关闭上下文 | — |
| 保活期内，同一个 Gate 上用同一个 roamingId `BindRoaming` | 新 Session 接上原来的上下文，路由一条都不变 | 目标端每个 Terminus 的 `OnResume` |
| 在线时，同一个 Gate 上同一个 roamingId 再次 `BindRoaming`（顶号） | 上下文改绑到新 Session，旧 Session 只解除绑定，**不会被断开**，要踢就自己在 `BindRoaming` 之前处理 | — |
| 另一个 Gate 上 `BindRoaming` + `OpenRoute` 到同一个 Scene | 目标端已有的 Terminus（连同绑定的实体）换归属，原 Gate 的这条路由被摘除；原上下文的最后一条路由被接管后，原上下文和它的 Session 被关闭 | 目标端的 `OnTakeover`；原 Gate 的 `RoamingLifecycle.OnEvicted` |

## 3. 目标 Scene：处理消息与推送

漫游处理器写在目标 Scene 上，用 `Roaming`（单向）或 `RoamingRPC`（请求），完整规则见 [消息处理器](message-handler.md#5-漫游消息roaming-与-roamingrpc)：

```csharp
using Fantasy.Roaming;

// TEntity 是接收消息的对象：
//   Terminus 没绑定实体时写 Terminus；用 BindEntity 绑定了实体后写实体的类型（比如 Player）；写 IEntity 两种都能收。
//   写错时抛 InvalidCastException（Roaming type conversion error），请求类的处理器会给客户端回 ErrRpcFail。
[Message("Map")]
public sealed class C2M_TestRoamingMessageHandler : Roaming<Terminus, C2M_TestRoamingMessage>
{
    protected override async FTask Run(Terminus terminus, C2M_TestRoamingMessage message)
    {
        // 推给客户端：先发到 Gate 的上下文，再转给当前的 Session。客户端离线保活期间推送会被丢弃，等 OnResume 再补发。
        var push = M2C_TestRoamingPushMessage.Create();
        push.Tag = $"{terminus.Scene.SceneConfigId}|{terminus.RoamingId}";
        terminus.SendToClient(push);
        await FTask.CompletedTask;
    }
}

// 不在处理器里时（比如定时器回调），按 roamingId 找 Terminus：
if (scene.TerminusScheduler.TryGet(roamingId, out var terminus)) terminus.SendToClient(M2C_TestRoamingPushMessage.Create());
// 绑定了实体时也可以从实体反查：player.GetTerminus()，任意 IEntity 用 entity.GetTerminus(scene)
```

同一条消息要推给很多玩家（广播）时，用 `Terminus.BroadcastToClient`：消息只序列化一次，发往同一个 Gate 的玩家合成一个内网包，Gate 再分发给各自的客户端。

```csharp
// 这些 Terminus 要在同一个 Scene 上，在它的线程调用；玩家可以分布在不同的 Gate 上。
// 已销毁的 Terminus 自动跳过，客户端不在线时丢弃；同一个 Terminus 在集合里出现几次就会收到几次。
Terminus.BroadcastToClient(termini, M2C_TestRoamingPushMessage.Create());
```

Gate 和调用方要用同一个框架版本：旧版本的 Gate 不认识广播包，会直接丢弃，客户端收不到也不报错。升级时先升级 Gate，再让其他 Scene 开始调用。

客户端照常用生成的扩展方法发送，比如 `await session.C2M_TestRoamingRequest("ping")`，用普通的 `Message<T>` 接收推送。Gate 还没为这个连接打开路由时，漫游**请求**立即收到错误码（`ErrRoamingNoRoute` 等），不会卡住；漫游**单向消息**直接丢弃。

## 4. TerminusLifecycle 与 BindEntity

Terminus 创建、重连、传送、销毁时要执行自己的代码，就写一个 `TerminusLifecycle`。下面的例子在 Map 上创建玩家实体并绑定到 Terminus，传送时用 `TransferPayload` 带走数据：

```csharp
using Fantasy.Assembly;
using Fantasy.Roaming;

// [Collectible("Map")] 自动注册（热重载时替换）。同一个 Scene 上每种 roamingType 只能有一个，
// 不带参数的 [Collectible] 作用于所有 Scene，再写一个 [Collectible("Map")] 的同类型就会冲突。
// 实例在所有 Terminus 之间共用，不要在字段里存单个玩家的状态，状态放在绑定的实体上。
[Collectible("Map")]
public sealed class MapTerminusLifecycle : TerminusLifecycle
{
    public override int RoamingType => Fantasy.RoamingType.MapRoamingType;

    // Gate OpenRoute、Terminus 在本 Scene 新建时。args 是 OpenRoute 传来的参数，可能为 null。
    protected override async FTask OnCreate(Terminus terminus, byte[] args)
    {
        var player = Entity.Create<Player>(terminus.Scene);
        player.Name = args == null ? "unknown" : Encoding.UTF8.GetString(args);

        // 绑定后，发给这个 Terminus 的漫游消息交给 player 处理，处理器的 TEntity 写 Player。
        //   实体必须已经在当前 Scene 里；一个 Terminus 只能绑一个，重复绑定抛 InvalidOperationException。
        //   autoDispose = true：Terminus 销毁时一起销毁实体。反过来，实体被销毁时 Terminus 一定会关闭，Gate 的路由变为损坏。
        //   在 OnCreate / OnTransferIn 里调用立即完成；之后再调用，框架会让 Gate 暂停路由、换好地址再放行，消息不丢不乱序。
        //   返回 0 表示成功，否则是错误码。
        await terminus.BindEntity(player, autoDispose: true);
    }

    // 玩家从别的 Gate 登录、接管了这个 Terminus。Terminus 和实体不变，通常在这里给新连接补发全量状态。
    protected override async FTask OnTakeover(Terminus terminus, byte[] args) => await FTask.CompletedTask;

    // 客户端在保活期内重连，路由没变，通常在这里补发全量状态。
    protected override async FTask OnResume(Terminus terminus)
    {
        terminus.SendToClient(M2C_TestRoamingPushMessage.Create());
        await FTask.CompletedTask;
    }

    // 即将传送离开。这时 Gate 已经暂停路由，之前转发来的消息都已到达。把要带走的数据写进 TransferPayload。
    // 这里越慢，Gate 排队越久，保持短小。
    protected override async FTask OnTransferOut(Terminus terminus, UInt128 targetScenePeerId)
    {
        terminus.TransferPayload = Encoding.UTF8.GetBytes(((Player)terminus.Entity).Name);
        await FTask.CompletedTask;
    }

    // OnTransferOut 执行过之后传送失败，Terminus 留在本 Scene。OnTransferOut 做了什么，这里就撤销什么；
    // 完成后，排队的消息才发回本 Scene。
    protected override async FTask OnTransferFailed(Terminus terminus, uint errorCode) => await FTask.CompletedTask;

    // 新 Scene 上：从别的 Scene 传送进来，payload 是原 Scene 写的 TransferPayload。重建实体并重新绑定。
    protected override async FTask OnTransferIn(Terminus terminus, byte[] payload)
    {
        var player = Entity.Create<Player>(terminus.Scene);
        player.Name = Encoding.UTF8.GetString(payload);
        await terminus.BindEntity(player, autoDispose: true);
    }

    // Terminus 即将离开本 Scene，这个方法完成后才销毁。reason：
    //   RouteClosed      Gate 关闭了路由（CloseRoute、上下文关闭、保活超时）
    //   Closed           目标端自己关闭：调用了 terminus.CloseAsync() / Dispose()、绑定的实体被移除、Scene 正在关闭
    //   Transfer         已经传送到另一个 Scene
    //   TransferFailed   传送到本 Scene 的过程失败，刚建好的 Terminus 被撤销，原 Scene 上的仍然有效
    protected override async FTask OnDispose(Terminus terminus, TerminusDisposeReason reason) => await FTask.CompletedTask;
}

public sealed class Player : Entity
{
    public string Name;
}
```

## 5. 传送

在目标 Scene 上调用 `terminus.Transfer`，比如在漫游请求里：

```csharp
[Message("Map")]
public sealed class C2M_TestRoamingRequestHandler : RoamingRPC<Player, C2M_TestRoamingRequest, M2C_TestRoamingResponse>
{
    protected override async FTask Run(Player player, C2M_TestRoamingRequest request, M2C_TestRoamingResponse response, Action reply)
    {
        // 传送到配置里的另一个 Map（只能传到已有的 Scene，运行时不能新增 Scene）。
        // 成功返回 0，当前 Scene 上的 Terminus 被销毁（OnDispose 的原因是 Transfer）；目标就是当前 Scene 时直接返回成功。
        // 调用时这个 Terminus 上不能有其他正在执行的异步逻辑。
        var target = Config.Server.GetSceneBySceneType("Map").First(x => x.Id != player.Scene.SceneConfigId);
        response.ErrorCode = await player.GetTerminus().Transfer(target.PeerId);
    }
}
```

传送的顺序：Gate 暂停路由，客户端的新消息开始排队 → 原 Scene 上执行实体的 `TransferOutSystem` 和 `OnTransferOut` → 新 Scene 新建 Terminus，执行 `OnTransferIn` 和实体的 `TransferInSystem` → Gate 把路由切到新 Scene，排队的消息按顺序放行 → 原 Scene 执行 `OnDispose(Transfer)`。

**消息不丢、不乱序**：从 Gate 暂停路由到传送结束，客户端发来的漫游消息，以及 Gate 自己 `Send` / `Call` 的消息，都在 Gate 排队。成功后按发送顺序送到新 Scene，失败后按顺序送回原 Scene。唯一的例外是传送超过 `migrateTimeout`，或者排队超过 `maxPendingPackets`：这时路由损坏，排队的请求以 `ErrRoamingRouteBroken` 失败。

带走数据有两种方式：

| 方式 | 做法 | 原 Scene 上的实体 |
|------|------|------------------|
| 业务数据 | 像上面的例子那样，`OnTransferOut` 写 `TransferPayload`，`OnTransferIn` 重建实体并 `BindEntity` | 按绑定时的 `autoDispose` 决定是否销毁 |
| 框架搬运实体 | 绑定的实体标 `[MemoryPackable]`、`partial` 和 `[EntitySerialize(Transfer = true)]`，框架连同同样标了 `Transfer` 的组件一起带走，在新 Scene 还原并重新绑定。`OnTransferIn` 时 `terminus.Entity` 已经可用 | **一定销毁** |

开关的细节见 [Entity · 序列化](entity.md#7-序列化entityserialize)。

传送失败时 `Transfer` 返回非 0，Terminus 留在原 Scene：

- `ErrRoamingNotReady`：Terminus 正在迁移中，或者还在 `OnCreate` / `OnTransferIn` 里，Gate 还不知道它的地址。所以不要在这两个回调里直接传送。
- `ErrRoamingMigrateFailed` 等：目标 Scene 拒绝（比如目标上已经有这个 roamingId 的 Terminus、目标正在关闭），或者通信出错。
- `ErrRoamingVersionMismatch` 等：Gate 拒绝开始迁移。

只有 `OnTransferOut` 已经执行之后才失败的，才会调用 `OnTransferFailed`。前两种“还没开始”的情况直接返回错误码，不调用任何回调。

## 6. RoamingLifecycle：Gate 上的路由损坏与被顶号

```csharp
// 写法和 TerminusLifecycle 一样，每个 Scene 每种 roamingType 只能有一个。框架不等待这些方法完成。
[Collectible("Gate")]
public sealed class GateMapRoamingLifecycle : RoamingLifecycle
{
    public override int RoamingType => Fantasy.RoamingType.MapRoamingType;

    // 路由损坏。路由还在上下文里，但 HasRoute 为 false，经它的请求立即收到 ErrRoamingRouteBroken。
    // 框架不会自动恢复，所以每种 roamingType 都应该写这个回调，由你决定重新 OpenRoute、CloseRoute 还是让玩家下线。reason：
    //   TerminusClosed      目标端关闭了 Terminus（调用了 Close / Dispose、绑定的实体被移除、目标 Scene 正在关闭）
    //   SceneDisconnected   到目标 Scene 的连接断开
    //   MigrateTimeout      传送在 migrateTimeout 内既没提交也没取消
    //   QueueOverflow       传送期间排队超过 maxPendingPackets
    protected override async FTask OnRouteBroken(RoamingContext context, RoamingRouteBrokenReason reason)
    {
        if (!context.IsOnline)
        {
            context.Close(); // 客户端已经离线，直接关闭
            return;
        }

        var mapPeerId = Config.Server.GetSceneBySceneType("Map")[0].PeerId; // 真实项目按业务选，比如回到玩家所在的地图
        if (await context.OpenRoute(Fantasy.RoamingType.MapRoamingType, mapPeerId) != FrameworkErrorCode.Success)
        {
            context.Close();
        }
    }

    // 这条路由的 Terminus 被另一个 Gate 的上下文接管（玩家在别的 Gate 登录了），路由已被摘除。
    protected override async FTask OnEvicted(RoamingContext context) => await FTask.CompletedTask;
}
```

Scene 关闭时，先关闭本 Scene 上的全部 `RoamingContext`，再关闭全部 Terminus。这些 Terminus 以 `Closed` 走 `OnDispose`，对应 Gate 上的路由变为损坏（`TerminusClosed`）。

## 7. 服务器内部发给玩家

服务器内部也可以给某个玩家的 Terminus 发消息，不用关心他现在在哪个 Scene。这类协议写在 `Inner/` 里，接口用 `IPeerRoamingMessage` / `IPeerRoamingRequest` / `IPeerRoamingResponse`：

```protobuf
// 归属写发送方和处理方：Gate 发给 Map 上的 Terminus 就写 "Gate,Map"，Map 发给 Chat 就写 "Map,Chat"。
option (NetworkProtocol) = "Gate,Map";

// 和客户端的漫游协议一样，最后一个参数是走哪种路由
message G2M_Note // IPeerRoamingMessage,MapRoamingType
{
	string Text = 1;
}
message G2M_AskRequest // IPeerRoamingRequest,M2G_AskResponse,MapRoamingType
{
	int32 Value = 1;
}
message M2G_AskResponse // IPeerRoamingResponse
{
	int32 Value = 1;
}
```

```csharp
// Gate 上：发给 message.RoamingType 对应的 Terminus。路由正在传送时，等传送结束再发
context.Send(G2M_Note.Create());
var request = G2M_AskRequest.Create();
request.Value = 4;
var result = await context.Call(request);

// 另一个 Terminus 上：发给同一个 roamingId 在另一种 roamingType 上的 Terminus（比如 Map → Chat）。
// 第一次向 Gate 查询地址并缓存，之后直接发送，保持发送顺序。
terminus.Send(G2M_Note.Create());

// 路由不可用时 Send 丢弃消息，Call 返回带错误码的响应（如 ErrRoamingNoRoute）；上下文或 Terminus 已释放时 Call 抛 ObjectDisposedException。
// Call 返回 IPeerResponse，先查 ErrorCode 再用模式匹配取具体类型，直接强转可能抛 InvalidCastException（原因同服务器间通信）。
if (result.ErrorCode == FrameworkErrorCode.Success && result is M2G_AskResponse ask) { }

// 处理器照常用 Roaming / RoamingRPC，写在 Terminus 所在的 Scene 上
[Message("Map")]
public sealed class G2M_AskRequestHandler : RoamingRPC<Terminus, G2M_AskRequest, M2G_AskResponse>
{
    protected override async FTask Run(Terminus terminus, G2M_AskRequest request, M2G_AskResponse response, Action reply)
    {
        response.Value = request.Value + 200;
        await FTask.CompletedTask;
    }
}
```

## 8. 配置与错误码

```jsonc
// Fantasy.jsonc 根节点，可以不写。≤ 0 时用默认值，代码里用 Config.Roaming.MigrateTimeout / MaxPendingPackets 读取。
"roaming": {
  "migrateTimeout": 10000,    // 一次传送（或运行中的 BindEntity）最多等多久，毫秒。超过后路由损坏（MigrateTimeout）
  "maxPendingPackets": 256    // 传送期间每条路由最多排队多少个包。超过后路由损坏（QueueOverflow）
}
```

| 错误码 | 值 | 含义 |
|------|----|------|
| `ErrRoamingNotReady` | 100000005 | 路由还在建立中；或 Terminus 正在迁移、还没上报地址，暂时不能传送 |
| `ErrRoamingClosed` | 100000007 | 漫游上下文、Terminus 或调度器已关闭 |
| `ErrRoamingNoRoute` | 100000008 | 这种 roamingType 没有路由：没 `BindRoaming`、没 `OpenRoute`、已 `CloseRoute`、上下文已保活超时，或者协议声明的 roamingType 和打开的不一致 |
| `ErrRoamingRouteBroken` | 100000009 | 路由已损坏，要重新 `OpenRoute` |
| `ErrRoamingVersionMismatch` | 100000010 | 迁移携带的路由版本已过期，或路由不在可以迁移的状态 |
| `ErrRoamingMigrateFailed` | 100000011 | 传送失败：没等到 Gate 的确认，或和新 Scene 通信出错 |

`OpenRoute`、`CloseRoute`、`BindEntity`、`Transfer` 的运行时结果都用错误码返回，一定要检查；参数错误（roamingType 为 0、实体为 null、实体不在本 Scene 或已被绑定）仍然抛异常。客户端收到这些错误码时，通常提示后重新登录，让 Gate 重新 `BindRoaming` + `OpenRoute`。

## 相关文档

- [网络协议定义](protocol.md)
- [消息处理器](message-handler.md)：`Roaming`、`RoamingRPC`
- [服务器间通信](inner-messaging.md)
- [Entity 实体与组件](entity.md)：`TransferOutSystem`、`TransferInSystem`、`[EntitySerialize(Transfer = true)]`
- [Scene 与生命周期](scene-lifecycle.md)
