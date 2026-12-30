<!-- 由 Docs/03-Networking/05-InnerMessaging.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 服务器间通信（PeerMessenger）

服务器由多个 Scene 组成，Gate 接入客户端，Map 跑地图逻辑，Chat 处理聊天。它们之间要互相发消息，比如 Gate 收到客户端请求后让 Map 执行操作，再把结果带回客户端。

这种 Scene 之间的通信由每个 Scene 自带的 `scene.PeerMessenger` 负责：`Send` 发单向消息，`Call` 发请求并等待响应。发送方不用关心目标在哪：目标在同一个进程里时不走网络，直接投递到目标 Scene 的线程；在其他进程或机器上时，自动连接对方的 `innerPort`，之后复用这条连接。两种情况调用方式完全一样，Scene 部署在哪只取决于 `Fantasy.jsonc`。

## 1. 定义内网协议

内网协议写在协议目录的 `Inner/` 里，写法见 [网络协议定义](protocol.md)：

```protobuf
// 一次请求涉及的两端，都要写进协议归属：
//   目标 Scene 要认出请求的协议号，找不到收件实体时才能回正确类型的错误响应；
//   发起方要认出响应的协议号，才能解析回包。
// 所以请求和响应写在同一个文件里，归属同时写上发起方和处理方。
option (NetworkProtocol) = "Gate,Map";

// 单向消息，用 Send 发，处理器基类 Peer
message G2M_TestEmptyMessage // IPeerMessage
{
}
// 请求，用 Call 发，处理器基类 PeerRPC
message G2M_TestRequest // IPeerRequest,M2G_TestResponse
{
	string Tag = 1;
}
// 响应，自带 ErrorCode
message M2G_TestResponse // IPeerResponse
{
	string Tag = 1;
}
```

漏写的后果：

| 漏写 | 现象 |
|------|------|
| 归属里没有发起方（比如只写了 `"Map"`） | 发起方解析不了回包，`Call` **立刻**抛 `InvalidOperationException`，提示“这个协议没有标注 'Gate'” |
| 归属里没有目标 Scene，目标上也没有处理器 | 目标不认识这个协议号，直接忽略消息，发起方等到 **20 秒超时** |

HTTP Scene（比如类型为 `Web`）用 `PeerMessenger` 访问其他 Scene 时也一样，协议归属要写上 `Web`。

## 2. 找到目标

`Send` 和 `Call` 的第一个参数是目标的 **peerId**，里面编码了进程 Id 和 Scene Id。框架按其中的 Scene Id 把消息送到目标 Scene，目标 Scene 再用完整的 peerId 在自己的实体表里找到收件人：

```csharp
// 发给 Scene 本身：用 Scene 的 PeerId，处理器的 TEntity 写 Scene
var maps = Config.Server.GetSceneBySceneType("Map");            // 所有 Map
var mapsInWorld1 = Config.Server.GetSceneBySceneType(1, "Map"); // 世界 1 的所有 Map
var mapPeerId = maps[0].PeerId;

// 按 Scene 目录找：会跳过刚连接失败、暂时不可达的 Scene，适合挑选目标，见“服务发现”一文
var reachable = Fantasy.Discovery.SceneDirectory.GetBySceneType("Map");

// 发给某个实体：用目标 Scene 上那个实体的 PeerId（一般由对方通过消息告诉你），处理器的 TEntity 写这个实体的类型。
// 实体的 PeerId 是运行时 Id，每次创建都不同，实体销毁后就失效，不要存进数据库当长期地址。
var playerPeerId = player.PeerId;
```

要跟着玩家在多个 Scene 之间移动的消息，用 [漫游](roaming.md)，不要自己记录对方实体的 peerId。

## 3. 发送

```csharp
// 单向消息：等对端执行完 Peer 处理器、回了回执才完成。回执带错误码时以 InvalidOperationException 结束。
await scene.PeerMessenger.Send(mapPeerId, G2M_TestEmptyMessage.Create());

// 请求：收到响应就完成，不管 ErrorCode 是多少。要自己检查 ErrorCode，再转成具体的响应类型。
var result = await scene.PeerMessenger.Call(mapPeerId, new G2M_TestRequest { Tag = "hello" });

// 先检查 ErrorCode，再用模式匹配取具体类型，不要直接写 (M2G_TestResponse)await Call(...)：
// 请求协议在目标 Scene 上没注册时，框架回的错误响应是通用的 PeerResponse，直接强转会抛 InvalidCastException。
if (result.ErrorCode != 0 || result is not M2G_TestResponse response)
{
    Log.Warning($"Map 返回错误码 {result.ErrorCode}");
    return;
}
Log.Debug(response.Tag);

// scene.Send(...) / scene.Call(...) 是同样功能的简写。
//
// 只能在所属 Scene 的线程上用（消息处理器、定时器、SceneLifecycle、HTTP 控制器的 Action 都在这条线程上），
// await 之后回到发起方 Scene 的线程继续执行。
// 消息发出后归框架所有，会被自动回收，不要再读写同一个对象；要重复发送就用 Create(autoReturn: false)。
// 同进程的本地投递也会先序列化成字节，两个 Scene 不共享消息对象，不能借消息传递对象引用。
// 消息大小受 network.maxMessageSize 限制。
```

同一条单向消息要发给多个地址（广播）时，用 `Broadcast`：消息只序列化一次，发完按 `AutoReturn` 归还一次。

```csharp
// 不等回执，不能 await：对端不存在、连接断开时消息被直接丢弃，发送方察觉不到。需要确认送达就逐个 await Send。
// 地址可以分布在不同的 Scene 上；同一个地址在集合里出现几次就会收到几次。
scene.PeerMessenger.Broadcast(mapPeerIds, G2M_TestEmptyMessage.Create());
```

在 `SceneLifecycle.OnCreate` 里可以发消息，但排在后面创建的 Scene 可能还没就绪，不要依赖它们。`OnDestroy` 时网络仍然可用。

## 4. 接收

接收方写 `Peer`（单向）或 `PeerRPC`（请求）处理器，用 `[Message("Map")]` 指定在哪种 Scene 上生效，完整写法见 [消息处理器](message-handler.md#4-内网消息peer-与-peerrpc)。几个和发送方相关的行为：

- `Peer` 处理器 `Run` 结束后（**抛异常也一样**）自动回一个 `ErrorCode = 0` 的回执，发送方的 `await Send` 正常完成，察觉不到对端失败。需要知道处理结果就改用请求。
- `Broadcast` 发来的消息同样由 `Peer` 处理器接收，写法没有区别，只是不回回执。
- `PeerRPC` 处理器抛异常且还没回复时，响应的 `ErrorCode` 是 `ErrRpcFail`。
- 处理器的 `TEntity` 和收件实体类型不符时，目标 Scene 日志里有 `InvalidCastException`，**不回任何包**，发送方等到 20 秒超时。发给 Scene 的 peerId 时 `TEntity` 要写 `Scene`。

## 5. 超时、断线和错误

| 情况 | `Send` | `Call` |
|------|--------|--------|
| 正常 | 完成 | 返回响应 |
| `peerId` 为 0 | 以 `ArgumentOutOfRangeException` 结束 | **同步**抛 `ArgumentOutOfRangeException` |
| 目标 Scene Id 不在 Scene 目录里 | 以 `KeyNotFoundException` 结束 | **同步**抛 `KeyNotFoundException` |
| 目标 Scene 上找不到这个 peerId 的实体 | 以 `InvalidOperationException` 结束 | 返回响应，`ErrorCode` 为 `ErrNotFoundPeer`（100000003） |
| `PeerRPC` 处理器抛异常 | — | 返回响应，`ErrorCode` 为 `ErrRpcFail`（100000002） |
| 归属里没有发起方 | —（回执是框架内置类型，所有 Scene 都认识） | 立刻以 `InvalidOperationException` 结束 |
| 处理器的 `TEntity` 类型不符 | `TimeoutException` | `TimeoutException` |
| 连接断开、目标不可达 | `PeerDisconnectedException` | `PeerDisconnectedException` |
| 20 秒内没有响应 | `TimeoutException` | `TimeoutException` |

“同步抛”是指调用 `Call` 时直接抛出，而不是从返回的 `FTask` 里抛。写成 `await` 并放在 `try` 里时，两种都能被同一个 `catch` 接住：

```csharp
using Fantasy.Exceptions;

try
{
    var result = await scene.PeerMessenger.Call(mapPeerId, new G2M_TestRequest { Tag = "hello" });
    if (result.ErrorCode != 0 || result is not M2G_TestResponse response) return;
    // 使用 response
}
catch (PeerDisconnectedException e)
{
    // 到这个 Scene 的连接断开时，所有发往它、还在等待的调用立刻以这个异常结束，不用等到超时；发往其他 Scene 的不受影响。
    // 触发情况：TCP 连接失败或中途断开；目标 Scene 关闭；服务发现报告目标下线；
    //   目标刚连接失败过：框架把它标记为不可达 5 秒，期间发往它的跨进程调用直接失败，之后再重新尝试连接。
    // 请求可能已经被对端执行，也可能没有。扣款、发奖这类操作重试前要保证幂等。
    Log.Warning($"到 Scene {e.SceneId} 的连接断开");
}
catch (TimeoutException e)
{
    // 超时固定 20 秒，目前不能配置。异常信息形如 "Fantasy.G2M_TestRequest timed out after 20000 ms."
    // 超时之后才到的响应直接丢弃。
    Log.Warning(e.Message);
}
```

这些异常在处理器里没被捕获时，`MessageRPC` / `PeerRPC` / `RoamingRPC` 会把它变成给上游的 `ErrRpcFail`。

## 6. 本地投递与 TCP

```jsonc
"processes": [
  {
    "id": 1,
    "scenes": [
      // 每个 Scene 都必须配 innerPort，同一台机器上不能重复。内网始终是 TCP，和 outer.protocol 无关。
      // 这里 Gate 和 Map 在同一个进程，它们之间走本地投递：打好的包直接放进目标 Scene 的线程，省掉 Socket 收发。
      // 把 Map 移到另一个进程，就自动改走 TCP 连接对方的 innerPort，业务代码不用改。
      { "id": 1, "world": 1, "type": "Gate", "innerPort": 10001, "outer": { "protocol": "TCP", "port": 20000 } },
      { "id": 2, "world": 1, "type": "Map",  "innerPort": 10002 }
    ]
  }
]
```

两种方式都会先把消息序列化成字节。断线检测上，本地投递在目标 Scene 关闭时立即通知发起方，TCP 在连接断开时通知。监听地址用 `innerBindIP` 配置，见 [配置详解](configuration.md)。

## 相关文档

- [消息处理器](message-handler.md)：`Peer`、`PeerRPC` 的写法
- [网络协议定义](protocol.md)
- [漫游与传送](roaming.md)
- [服务发现](scene-discovery.md)：`SceneDirectory`
- [Scene 与生命周期](scene-lifecycle.md)
