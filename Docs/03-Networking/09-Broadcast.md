# 服务端广播与单向投递

在发送方 Scene 的线程上调用。只有接收者看到的完整消息相同时，才能共用一次编码。私有字段、按玩家生成的增量和不同的分片要分别投递。

| 目标 | 调用 | 发送行为 |
| --- | --- | --- |
| 同一个 Scene 的外网连接 | `Session.Broadcast(sessions, message)` | 去重并跳过断开的连接，一次编码，各连接共享只读外网包 |
| 一个内网地址 | `scene.PeerMessenger.Post(peerId, message)` | 不登记等待记录，不回执 |
| 多个内网地址 | `scene.PeerMessenger.Broadcast(peerIds, message)` | 按地址去重，每个地址独立写入 PeerId，不回执 |
| 多个漫游终端对应的客户端 | `scene.RoamingScheduler.Broadcast(termini, message)` | 按 RoamingContext 去重，按 Gate 分组，Gate 逐人校验后转发 |

三个 `Broadcast` 返回提交的目标数。断线、路由变化、Gate 过滤和后续网络错误都可能影响实际送达。需要框架回执时继续使用 `await scene.PeerMessenger.Send(...)`，需要业务响应时使用 `Call`。批量发送中途发生异常时，已经提交的包不会撤回。

## 本地连接和内网消息

广播在当前 Scene 线程完成编码、分组和投递，返回时不等待网络写完。原消息在调用结束时按 `AutoReturn` 归还。已编码的字节由各通道持有，最后一个引用释放后才回到原有的 `NetworkBufferPool`。慢连接可能延长这份缓冲区的占用时间。

```csharp
// 同一 Gate 上的客户端
Session.Broadcast(sessions, G2C_TestEmptyMessage.Create());

// 内网通知，目标是 Scene 或实体的 UInt128 PeerId
scene.PeerMessenger.Post(mapPeerId, G2M_TestEmptyMessage.Create());
scene.PeerMessenger.Broadcast(mapPeerIds, G2M_TestEmptyMessage.Create());
```

只传通知协议。外网支持普通通知和漫游通知，内网支持 Peer 和 PeerRoaming 通知。请求和响应不能广播。即使目标集合为空或序列化失败，框架也会按 `AutoReturn` 归还消息一次。如果调用后还要使用对象，用 `Create(false)` 并由调用方负责释放。

### 记录单个连接的发送失败

`Session.Broadcast` 遇到某个连接同步发送抛错时跳过该连接，继续提交剩余目标。失败的连接不计入返回值，同一个连接即使在集合中重复出现也只尝试一次。单目标发送抛错时返回 0。两参数调用由框架记录异常。需要逐用户统计时，传入同步的 `Action<Session, Exception>`。

```csharp
// userBySession 保存投递前的 Session 与用户映射。
var failed = 0;
var submitted = Session.Broadcast(sessions, push, (session, error) =>
{
    failed++;
    Log.Error($"Broadcast failed. UserId:{userBySession[session]} {error}");
});
```

回调收到原 Session 对象和原始异常。连接可能已在发送过程中关闭，`PeerId` 也可能已清空。回调里可用 Session 对象查找投递前保存的用户信息。回调自身抛错时，框架记录两项异常并继续。请勿在回调中修改正在枚举的集合。

空目标、已关闭的 Session 和重复项直接跳过，不触发回调。协议或目标校验、集合枚举和消息编码异常仍然向调用方抛出。提交后的异步写入失败不在本次回调范围内。

## 跨 Gate 推送

```csharp
// 在地图 Scene 调用，termini 是本 Scene 中已选好的多个 Terminus。
var submitted = scene.RoamingScheduler.Broadcast(termini, M2C_TestRoamingPushMessage.Create());
```

发送方 Scene 需要注册该 Outer 协议的序列化器。框架在发送方生成一次完整外网包，把接收者列表和消息一起发给各 Gate。Gate 检查当前连接、漫游类型、源 Scene 和 Terminus 控制地址。同一批通过校验的连接共享接收缓冲区，只发送其中的外网帧。Gate 无需反序列化业务消息。外网协议和客户端都不用改。

默认投递给该 RoamingContext 当前绑定的连接。若只允许原连接接收，可传入绑定时保存的 Session.PeerId。以下示例使用业务维护的 `Dictionary<UInt128, UInt128>`，键为 Terminus.PeerId。选择器返回 0 会跳过该目标。

```csharp
scene.RoamingScheduler.Broadcast(termini, push,
    terminus => boundSessions.GetValueOrDefault(terminus.PeerId));
```

Gate 可以在初始化时设置同步过滤器。通过框架路由匹配后，过滤器对每个接收者执行一次。可用 `context.RoamingId`、`context.Session` 以及 `info.SourceScene`、`info.RoamingType`、`info.OpCode`、`info.ExpectedSession` 检查业务归属。返回 false 跳过当前接收者。已有的业务校验需要在接入时显式保留。

```csharp
gate.RoamingScheduler.BroadcastFilter = (context, info) =>
    CanReceive(context.RoamingId, context.Session, info.SourceScene, info.RoamingType, info.OpCode);
```

## 部署与包长

先升级参与广播的服务端，特别是接收广播的 Gate，再启用发送端。旧版 Gate 不识别新的内网广播包。普通单发和客户端握手版本保持不变。

每个 Gate 的内网包体包含 4 字节数量、每人 52 字节路由信息和一个完整外网包。超过 `Network.MaxMessageSize` 时按接收者拆批。连一个接收者都放不下时，调用会抛出异常，需要业务先拆分消息体。

## 发送缓冲区的所有权

单发和广播最终都调用通道的 `Send(NetworkPackStream)`。单发移交租借时的初始引用。广播在遍历期间保留初始引用，每次投递前调用内部的 `Retain()`。通道完成发送或丢弃包时调用一次 `Return()`。业务代码无需管理引用计数。

- TCP 和 WebSocket 持有引用直到写入完成。TCP 部分写入时只调整当前连接的偏移量。
- KCP 在 `Kcp.Send` 内部将数据复制到自己的分片，返回后即可释放该引用。
- 不同 Peer 的包头含各自的地址，仍需独立的内网包。同进程投递会原地切换为读取状态，各目标使用独立游标。
- 每个 Gate 收到的每个批次共用一份接收流。路由表保留到最后一个消费者完成，但不会发送给客户端。

## 回归测试

在仓库根目录运行 `dotnet test Tests/Fantasy-Next.Server.Tests -c Release`。测试使用独立 Scene、同进程通道、本机 TCP 回环、可延迟完成的 WebSocket 和 KCP 发送队列，不依赖外部数据库或运行中的 Gate。
