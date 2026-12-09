---
name: fantasy-add-message
description: 在 Fantasy 项目里新增一条网络消息的完整流程：选接口类型 → 写 .proto → 用 ProtocolExport 导出 → 写服务器 / 客户端处理器 → 写发送方 → 验证。覆盖客户端请求、服务器推送、服务器之间的请求、经 Gate 转发的漫游消息。用户说“加一个协议 / 接口 / 请求”“客户端要能调用 XX”“Gate 要去 Map 查 XX”“服务器要推送 XX 给客户端”“做一个 XX 功能”“用 Fantasy 实现 XX”且功能需要客户端和服务器或两个 Scene 之间通信时使用。用户说 Fantasy、fantasy、Fantasy-Next 都算。
---

# 新增一条消息

按顺序做，每一步都做完再进行下一步；最常见的问题都出在漏了某一端。规则的来龙去脉见 fantasy skill，本文引用的文档都在 `../fantasy/references/` 下。

## 1. 先定消息的种类

| 谁发给谁 | 是否要回复 | 写在 | 接口注释 | 接收方处理器 | 发送方怎么发 |
|----------|-----------|------|----------|--------------|--------------|
| 客户端 → 服务器 | 要 | `Outer/` | `// IRequest,响应名` + `// IResponse` | `MessageRPC<请求, 响应>` | `await session.请求名(...)` |
| 客户端 → 服务器 | 不要 | `Outer/` | `// IMessage` | `Message<T>` | `session.消息名(...)` |
| 服务器 → 客户端（推送） | — | `Outer/` | `// IMessage`，名字以 `X2C_` 开头 | 客户端 `Message<T>` 或 `session.On<T>` | `session.Send(X.Create())` |
| Scene → Scene | 要 | `Inner/` | `// IPeerRequest,响应名` + `// IPeerResponse` | `PeerRPC<TEntity, 请求, 响应>` | `await scene.PeerMessenger.Call(peerId, ...)` |
| Scene → Scene | 不要 | `Inner/` | `// IPeerMessage` | `Peer<TEntity, T>` | `await scene.PeerMessenger.Send(peerId, ...)` |
| 客户端 → 玩家所在的 Map（经 Gate 转发） | 要 / 不要 | `Outer/` | `// IRoamingRequest,响应名,路由类型` / `// IRoamingMessage,路由类型` | `RoamingRPC` / `Roaming` | 和普通请求一样调用 |

### 数据在 Map 这类内网 Scene 上时：漫游还是 Gate 转发

客户端只连 Gate，要拿 Map、Chat 上的数据有两种做法：

| | 漫游 | Gate 手动转发 |
|---|------|---------------|
| 协议 | 一条 `IRoamingRequest`，写在 Map 的文件里 | 一条客户端请求 + 一条 Scene → Scene 请求，两条都要按本流程做 |
| 处理器 | Map 上一个 `RoamingRPC` | Gate 上一个 `MessageRPC`，Map 上一个 `PeerRPC` |
| 推送 | Map 直接 `terminus.SendToClient(...)` | Gate 用 `session.Send(...)` |
| 前提 | Gate 已经为这个连接 `BindRoaming` + `OpenRoute`（一般在登录时做） | 无 |
| 适合 | 数据跟着玩家走（玩家所在的 Map、会传送） | Gate 要先校验、合并多个 Scene 的结果、做缓存，或者项目还没接入漫游 |

- 用户已经说明了做法（比如“Gate 去 Map 拿数据”），就照用户说的做。
- 用户没说明时，先在项目里搜 `BindRoaming` / `OpenRoute`，看漫游有没有接入，然后把这两种做法和你的建议告诉用户，让用户选。项目已经接入漫游时，一般建议用漫游，代码最少。
- 漫游的写法见 `roaming.md`：协议归属写目标 Scene；处理器的 `TEntity` 写 `Terminus` 或绑定的实体类型（`Terminus` 不能挂组件，玩家数据要挂在 `BindEntity` 绑定的实体上）；客户端照常用生成的扩展方法发送。

## 2. 找到协议目录和导出命令

在项目里找：带 `option (NetworkProtocol)` 的 `.proto` 文件所在的根目录（里面有 `Outer/`、`Inner/`、`RoamingType.conf`），以及导出命令（项目里的导出脚本，或 ProtocolExport 的 `launchSettings.json`）。都找不到就问用户，项目还没搭好的话先用 fantasy-setup。

## 3. 写 .proto

```protobuf
// 写进已有文件时，看清这个文件的 option (NetworkProtocol)：它决定哪些 Scene 认识这些协议。
//   客户端请求：写在处理它的 Scene 的文件里（如 Gate.proto，归属 "Gate"）。
//   Scene 之间的请求：发起方和处理方都要写进归属（如 "Gate,Map"），漏了发起方 Call 会立刻抛异常，漏了处理方会 20 秒超时。
//   漫游请求和 Map 推给客户端的消息：写在 Map 的文件里。
message C2G_SignInRequest // IRequest,G2C_SignInResponse
{
	int64 PlayerId = 1;
}
message G2C_SignInResponse // IResponse
{
	// 不要声明 ErrorCode，导出时自动加
	int64 Gold = 1;
}
```

- 命名用 `发送方2接收方_功能`：`C2G_`、`G2C_`、`G2M_`、`M2G_`、`M2C_`。推给客户端的必须以 `X2C_` 开头。
- `message`、`{`、`}` 各占一行；接口写在声明行的 `//` 后面，后面不要再跟别的说明文字。
- 字段类型、集合、枚举的写法见 `protocol.md`。

## 4. 导出

运行项目的导出命令，客户端和服务器的生成代码一起更新。不能运行时（没有导出工具、没装 SDK），把命令告诉用户，并说明导出之前项目编译不过（新的协议类还没生成）。

- 不要手改 `Generate/` 下的生成文件；要给消息类加成员，写 `partial class` 放到别的文件。
- `Outer.Cache` / `Inner.Cache` 跟 `.proto` 一起提交。
- 改的是已有消息的接口类型（比如 `IMessage` 改成 `IRequest`）时，先从 `.Cache` 里删掉这条消息再导出，否则会沿用旧的 OpCode。

## 5. 写处理器

放进**已经初始化过的程序集**（入口里调用了它的 `*_AssemblyInitializer().Initialize()`），并且**直接继承**框架基类，不要加自己的中间基类。

```csharp
[Message("Gate")] // 和 Fantasy.jsonc 里 Scene 的 type 一字不差
public sealed class C2G_SignInRequestHandler : MessageRPC<C2G_SignInRequest, G2C_SignInResponse>
{
    protected override async FTask Run(Session session, C2G_SignInRequest request, G2C_SignInResponse response, Action reply)
    {
        if (request.PlayerId <= 0) { response.ErrorCode = 1; return; } // 业务失败用 ErrorCode，不抛异常
        response.Gold = 100;                                           // 填好 response，Run 结束时自动回复，不用调用 reply()
        await FTask.CompletedTask;
    }
}

[Message("Map")]
public sealed class G2M_QueryLevelHandler : PeerRPC<Scene, G2M_QueryLevelRequest, M2G_QueryLevelResponse>
{
    // TEntity 是收件人的类型：发给 Scene 的 PeerId 写 Scene；发给某个实体的 PeerId 写那个实体的类型。
    // 写错的话收件方在 Run 之前抛异常、不回包，发起方等 20 秒超时。
    protected override async FTask Run(Scene scene, G2M_QueryLevelRequest request, M2G_QueryLevelResponse response, Action reply)
    {
        response.Level = 10;
        await FTask.CompletedTask;
    }
}

[Message] // 客户端处理推送：只能写无参的 [Message]
public sealed class G2C_KickHandler : Message<G2C_Kick>
{
    protected override async FTask Run(Session session, G2C_Kick message)
    {
        // .NET 客户端在 Session 自己的线程上执行，和界面交互要切线程；Unity 在主线程执行
        await FTask.CompletedTask;
    }
}
```

客户端接收推送还有第二种写法，不用写类，适合只在某个界面打开时才关心的消息：

```csharp
session.On<G2C_NewMail>(OnNewMail);   // 拿到 Session 后注册，泛型参数要写出来
session.Off<G2C_NewMail>(OnNewMail);  // 界面关闭时注销；Session 释放时会自动清空

void OnNewMail(Session session, G2C_NewMail message)
{
    // 同步回调，返回后 message 就回收：不要保存它，也不要在 await 之后再读
}
```

- 选哪种：不管哪个界面开着都要处理的（踢下线、数据同步）用 `Message<T>`；跟随界面或对象生命周期的用 `session.On<T>`。项目里已有的推送怎么写，就跟着怎么写。
- `session.On<T>` 只对这个 Session 生效，**重连得到新 Session 后要重新注册**。
- 两种可以同时存在：先执行处理器，`Run` 结束后再通知监听者。
- 细节见 `client-message.md`。

漫游处理器的 `TEntity` 写 `Terminus`（没绑定实体）或绑定的实体类型，见 `roaming.md`。

## 6. 写发送方

```csharp
// 客户端：导出后生成的同名扩展方法，字段按声明顺序变成参数。响应用完 Dispose
using var response = await session.C2G_SignInRequest(playerId);
if (response.ErrorCode != 0) { /* 提示用户 */ }

// 服务器之间：先查 ErrorCode 再模式匹配，不要直接强转；超时和断线转成业务错误码回给上游
try
{
    var result = await session.Scene.PeerMessenger.Call(mapPeerId, new G2M_QueryLevelRequest { PlayerId = id });
    if (result.ErrorCode != 0 || result is not M2G_QueryLevelResponse level) { response.ErrorCode = 2; return; }
    response.Gold = 100 + level.Level * 10;
}
catch (Exception e) when (e is TimeoutException or PeerDisconnectedException)
{
    response.ErrorCode = 2; // 服务暂时不可用，客户端可以重试
}

// 服务器推送：每次发送都 Create 一个新的，发出后不要再碰它
session.Send(G2C_Kick.Create());
```

目标 Scene 的 PeerId 用 `Config.Server.GetSceneBySceneType("Map")` 或 `SceneDirectory.GetBySceneType("Map")` 取，见 `inner-messaging.md`。

## 7. 验证

1. 客户端和服务器都构建通过。
2. 启动服务器，客户端调用一次，检查结果。
3. 出问题时按日志对照：

| 现象 | 原因 |
|------|------|
| 服务器日志 `Found Unhandled Message`，连接被断开 | 协议归属写了这个 Scene，但没有处理器：没标 `[Message]`、Scene 名大小写不对、继承了中间基类、程序集没初始化 |
| 消息发过去毫无反应，也没有日志 | 协议归属没写处理它的 Scene |
| `Call` 立刻抛“这个协议没有标注 'X'” | 内网协议归属漏了发起方 |
| `Call` 等 20 秒后 `TimeoutException` | 目标不认识协议号，或处理器的 `TEntity` 和收件人类型不符（目标日志里有 `Address type conversion error`） |
| 客户端收到 `ErrorCode = 100000002` | 处理器抛了异常，看服务器日志里的堆栈 |
| 客户端日志 `Found Unhandled Message`（只是警告，不断开） | 这条推送既没有 `Message<T>` 处理器，也没有 `session.On` 监听：处理器没标 `[Message]` 或程序集没初始化；`session.On` 还没调用，或注册在了重连前的旧 Session 上 |
| 漫游请求立刻返回 `ErrRoamingNoRoute` | Gate 还没为这个连接 `BindRoaming` + `OpenRoute` |

交付时说明：改了哪些文件；导出命令是否运行过；哪些没验证（没编译、没实际跑）。
