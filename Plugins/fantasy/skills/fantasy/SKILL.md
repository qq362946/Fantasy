---
name: fantasy
description: Fantasy C# 游戏服务器框架最新版本（代号 Next，含 .NET 与 Unity 客户端）的开发知识：Scene 线程模型、Fantasy.jsonc 配置、.proto 协议与 ProtocolExport 导出、消息处理器、PeerMessenger 服务器间通信、漫游与 Terminus 传送、Entity、事件、定时器、FTask、协程锁、MongoDB、HTTP、服务发现、热重载。只要项目引用了 Fantasy-Next.Server / Fantasy-Next.DotNet / com.fantasy.next.unity，或代码里出现 Fantasy.jsonc、`using Fantasy`、FTask、Session、Scene、[Message]、[Event]、[Collectible]、*_AssemblyInitializer、`option (NetworkProtocol)` 的 .proto，就使用这个 skill——包括写新功能、加协议和处理器、排查“消息没反应 / 连接被断开 / 处理器不执行 / 启动失败”、做部署和配置，用户说“用 Fantasy 实现 / 做 / 写 XX”“Fantasy 框架怎么 XX”，或提到 Fantasy、fantasy、Fantasy-Next、FantasyNext 时都使用；即使用户没有提到框架名字，只要项目里有上面这些特征也使用。
---

# Fantasy

Fantasy 是一个 C# 分布式游戏服务器框架。本 skill 讲的是它的最新版本（代号 Next，包名是 `Fantasy-Next.*`），API 和旧版本的 Fantasy 差别很大。写代码前先建立下面的思维模型，它决定了几乎所有 API 的行为；细节按第 4 节的索引去读 `references/` 里对应的文档。**以 `references/` 和项目里现有的代码为准**，不要凭记忆写旧版本 Fantasy 或 ET、Orleans 的 API。

## 1. 思维模型

- **Scene 是基本单位，一个 Scene 一条线程。** Gate、Map、Chat 都是 Scene，按 `type` 区分。消息处理器、定时器、事件、实体系统都在所属 Scene 的线程上串行执行，`await` 之后回到同一条线程，所以访问本 Scene 的数据不用加锁；反过来，**别的 Scene 的数据不能直接碰**，要发消息。
- **拓扑全在 `Fantasy.jsonc` 里**：机器 → 进程 → Scene 三层，运行时不能增删 Scene。Develop 模式一个系统进程跑全部，Release 模式按 `--pid` 一个进程一个系统进程，业务代码不变。
- **注册靠源码生成器，没有反射。** 每个程序集生成一个 `<程序集名>_AssemblyInitializer`（命名空间 `Fantasy.Generated`，程序集名里的 `.` 和 `-` 换成 `_`），**每个程序集都要在 `Host.Run` 之前 `await ...Initialize()` 一次**，漏了的程序集里的处理器、事件、实体系统全部静默失效。
- **协议是两端共用的语言。** `.proto` 写在 `Outer/`（客户端↔服务器，ProtoBuf）或 `Inner/`（服务器↔服务器，MemoryPack），用 ProtocolExport 导出成 C#，生成代码不要手改。
- **对象大多是池化的**：消息、实体、`FTask` 用完会回到对象池被复用，持有过期引用是一类典型 bug。
- **Entity 是可选的。** 不用 Entity 也能用框架；只有 Scene / Session 组件、MongoDB 存取、Terminus 传送实体依赖它。Unity 客户端的实体系统是另一个包（`com.fantasy.next.unity.entitas`），写法相同但 API 有差别，见 `unity-entity.md`，不要把服务器的 `PeerId`、`[Entity("Map")]`、`[EntitySerialize]` 写到 Unity 里。服务器的实体和 Scene 另有 `RuntimeId`（和 `PeerId` 同值），是为了和 Unity 共用代码，纯服务器代码照常用 `PeerId`。

## 2. 开工前先摸清项目

动手改之前，先在项目里确认这些，再按项目现有的写法来：

1. **`Fantasy.jsonc`**：有哪些 Scene `type`、哪个对外（`outer.protocol`）、World 有没有配数据库连接。`[Message("X")]`、`[Event("X")]`、`[Collectible("X")]`、协议的 `option (NetworkProtocol)` 都要和这里的 `type` 一字不差（区分大小写）。
2. **入口和程序集**：`Program.cs` 里初始化了哪些 `*_AssemblyInitializer`；新代码放进的程序集有没有被初始化。
3. **协议目录**：找 `Outer/`、`Inner/`、`RoamingType.conf` 所在的协议根目录，和导出命令（通常在 ProtocolExport 的 `launchSettings.json` 或项目脚本里）。改了 `.proto` 必须重新导出，两端一起更新。
4. **客户端类型**：.NET 控制台（`Client.Run`）、WPF/WinForms（`Client.Start` + `CloseAsync`），还是 Unity（`Client.Start`，主线程，程序集在菜单 Fantasy → 程序集注册里勾选）。

## 3. 最容易写错的地方

这些错误多数**不报错、只是静默不工作**，写完代码对照检查一遍。

**别写旧版本的 API**：网上和记忆里的 Fantasy 代码大多是旧版本，下面这些写法在新版本里不存在或不能用，写出来要么编译不过，要么不工作：

| 旧版本的写法 | 新版本的写法 |
|-------------|-------------|
| `Fantasy.Platform.*.Entry.Start()` / `Entry.Initialize()` | 服务器 `await new Xxx_AssemblyInitializer().Initialize(); Host.Run(args);`；客户端 `Client.Run` / `Client.Start` |
| `Scene.Create(...)` + `scene.Connect(..., 回调)` | `await Session.Connect(地址, NetworkProtocolType.TCP)` |
| `NetworkMessagingComponent.Call`、`scene.Call(...)` | `scene.PeerMessenger.Call(peerId, ...)` |
| 内网协议用 `IRequest` + `MessageRPC` | `IPeerRequest` + `PeerRPC<TEntity, 请求, 响应>` |
| `Fantasy.config`（XML）、包名 `Fantasy-Net` | `Fantasy.jsonc`（首次构建自动生成）、包名 `Fantasy-Next.Server` / `Fantasy-Next.DotNet` |
| `using Fantasy.Async` | `using Fantasy.Tasks` |

**注册与匹配**
- 处理器必须**直接**继承 `Message<T>` / `MessageRPC<,>` / `Peer<,>` / `PeerRPC<,,>` / `Roaming<,>` / `RoamingRPC<,,>`，中间夹一层自己的抽象基类就不会被注册。实体系统类、事件处理器必须标 `[Entity]` / `[Event]`。**实体类本身不标 `[Entity]`**，继承 `Entity` 就会被发现。
- 一次请求的**发起方和处理方都要写进协议的 `option (NetworkProtocol)`**（如 `"Gate,Map"`），否则发起方解析不了回包，`Call` 立刻抛异常；目标 Scene 不认识协议号时消息被直接忽略，发送方 20 秒后超时。
- 服务器上 Scene 认识某条协议却没有处理器时，会抛 `Found Unhandled Message` 并**断开这条连接**（内网则是断开两个 Scene 之间的连接）。加新协议时两端一起写。客户端收到没人处理的推送只记同名的警告，不断开。
- 客户端接收推送有两种方式：`[Message]` + `Message<T>` 处理器（全局，所有 Session 生效，能 `await`），和 `session.On<T>(回调)`（只在这个 Session 上，同步回调，`session.Off<T>` 注销，重连后的新 Session 要重新注册）。回调返回后消息就回收，不要保存它。
- `SceneLifecycle`、`HttpLifecycle`、`MongoDatabaseLifecycle`、`SceneDiscoveryLifecycle`、`RoamingLifecycle` / `TerminusLifecycle`（按 roamingType）每种 Scene 只能有一个；不带参数的 `[Collectible]` 也算进每种 Scene。

**异步与线程**
- 业务异步一律 `async FTask` / `FTask<T>`，不用 `async void`、`Task.Run`、`.Result`、`.Wait()`、`Thread.Sleep`（会卡住整个 Scene），`await` 普通 `Task` 时不要 `.ConfigureAwait(false)`（会离开 Scene 线程）。
- 一个 `FTask` 只能 `await` 一次。启动后不等待用 `.Coroutine()`，后台方法内部自己 `try/catch`；既没 `await` 也没 `.Coroutine()` 的 `async FTask`，异常会静默丢失。
- 只想消除“缺少 await”警告时写 `await FTask.CompletedTask;`（它不能 `return`）。
- 只在所属 Scene 的线程上使用该 Scene、它的 Session、`TimerScheduler`、`PeerMessenger`。第三方库的线程池回调要先 `scene.Context.Post(...)` 投递回来。
- “读 → await → 写”同一份数据的流程会被其他消息插队，用协程锁 `using (await scene.WaitCoroutineLock(duty, id)) { ... }` 排队；它不可重入。

**消息与 RPC**
- `MessageRPC` / `PeerRPC` / `RoamingRPC`：填好 `response` 就行，`Run` 结束时框架自动回复，**一般不用调用 `reply()`**；只有想在 `Run` 结束前提前回复（后面还有耗时 await）时才调用，调用后不要再改 `response`。业务失败用 `response.ErrorCode` 表达，不要抛异常（抛了会变成 `ErrRpcFail` = 100000002）。
- 服务器间 `Call` 收到响应就算完成，不管 `ErrorCode`。**先查 `ErrorCode`，再用模式匹配取具体类型**：`if (result.ErrorCode != 0 || result is not XxxResponse r) ...`，不要直接强转（目标没注册这个协议时回的是通用 `PeerResponse`，强转会抛异常）。
- `Call` 还会抛 `TimeoutException`（固定 20 秒）和 `PeerDisconnectedException`（目标进程挂了、重启或下线）。**在处理器里把它们捕获下来，转成业务错误码回给调用方**。不要指望“没捕获的异常框架会回 `ErrRpcFail`”：那样客户端只拿到一个笼统的“服务器出错”，分不清是自己的请求有问题还是服务暂时不可用、可以重试；服务器日志里还会因为一次正常的重启记下一串异常。断线时请求可能已经在对端执行过，扣款、发奖这类操作不要盲目重试。
- 消息用生成的 `Xxx.Create()` 创建，发出后归框架所有，不要再读写；同一条消息发给多个 Session 时用 `Session.Broadcast(sessions, Xxx.Create())`，只序列化一次，不要循环 `Send`；发给多个内网地址用 `scene.PeerMessenger.Broadcast(peerIds, Xxx.Create())`（不等回执）；推给多个漫游玩家用 `Terminus.BroadcastToClient(termini, Xxx.Create())`。响应用完 `Dispose`（`using var response = ...`）。
- 服务器推给客户端的消息以 `X2C_` 开头，客户端生成发送方法时靠这个前缀跳过它们。

**事件、定时器、生命周期**
- `scene.Publish` 只调用同步的 `EventSystem<T>`，`PublishAsync` 只调用 `AsyncEventSystem<T>`，互不触发；事件数据只能是 `struct` 或实体。定时器的事件型重载只触发同步处理器。
- 重复定时器不会自己停，Id 存起来，实体的 `DestroySystem` 里 `Remove(ref id)`。在 `OnDestroy` / `DestroySystem` 里新注册的定时器永远不会触发。
- `SceneLifecycle.OnCreate` 完成之后 Scene 才开始监听，适合加载数据；`OnDestroy` 在关闭时最先执行，网络和数据库都还能用，适合保存。`OnCreate` 抛异常 = 整个服务器启动失败。生命周期类每次调用都是新实例，状态放在 Scene 组件上，不放字段里。
- 服务器端 Session 没有断线事件：在 Session 上挂组件，断线逻辑写在组件的 `DestroySystem` 里。

**对象池与实体**
- 池化对象复用时**不会清空你自己的字段**：租到后完整赋值，归还 / 销毁前清理（实体在 `DestroySystem` 或重写的 `Dispose` 里）。跨调用持有实体用 `EntityReference<T>`，不要直接存实体。
- `Terminus` 不是 `Entity`，不能 `AddComponent` / `GetComponent`。要给漫游的玩家挂数据，在 `TerminusLifecycle.OnCreate` 里创建一个实体，`await terminus.BindEntity(entity, autoDispose: true)`，组件挂在这个实体上；漫游处理器的 `TEntity` 写这个实体的类型（见 `roaming.md`）。
- 实体的 `[EntitySerialize]` 三个开关互相独立：`MemoryPack`（自己序列化）、`Transfer`（Terminus 传送时带走）、`Database`（存 MongoDB）；前两个要求 `[MemoryPackable]` + `partial`。

## 4. 按任务找文档

需要细节时只读对应的那一两篇（都在 `references/` 下），不要一次全读：

| 要做的事 | 读 |
|----------|----|
| 安装、建项目、源码引用框架 | `install-package.md`、`install-source.md` |
| 服务器入口、初始化类的名字、多个程序集 | `startup-server.md` |
| .NET 客户端（控制台 / WPF / WinForms） | `startup-dotnet-client.md`、`session.md`、`client-message.md` |
| Unity 客户端 | `startup-unity.md`、`session.md`、`client-message.md` |
| `Fantasy.jsonc` 字段、多机多进程、环境变量 | `configuration.md` |
| 命令行参数、部署、优雅关闭、SIGTERM | `command-line.md` |
| Scene 线程模型、`SceneLifecycle`、Scene 上的调度器 | `scene-lifecycle.md` |
| 写 `.proto`：接口、字段类型、枚举、RoamingType | `protocol.md` |
| 导出协议、OpCode 缓存、生成代码怎么用 | `protocol-export.md` |
| 连接、收发、心跳、断线、推送、广播 | `session.md` |
| 写服务器的消息处理器、错误码、异常行为 | `message-handler.md` |
| 客户端接收服务器推送：`Message<T>` 处理器、`session.On` / `session.Off`；统一监听收发消息打日志：`Session.MessageSending` / `Session.MessageReceived` | `client-message.md` |
| Scene 之间发消息、超时与断线 | `inner-messaging.md` |
| 漫游路由、Terminus、传送、顶号重连 | `roaming.md` |
| HTTP 接口、ASP.NET Core 控制器 | `http.md` |
| 日志、接入 Serilog / NLog | `logging.md` |
| MongoDB 存取、条件查询、分表 | `database.md`（实体部分先看 `entity.md`） |
| 实体、组件、生命周期系统、序列化 | `entity.md` |
| Unity 客户端里的实体、组件、Update / LateUpdate / FixedUpdate 系统 | `unity-entity.md` |
| 事件 / 等待某件事发生 | `event.md` / `event-awaiter.md` |
| 延时、定时、重复执行 | `timer.md` |
| FTask、`Coroutine()`、`WaitAll`、取消令牌 | `ftask.md` |
| 并发读写同一数据要排队 | `coroutine-lock.md` |
| 对象池、池化集合 | `object-pool.md` |
| 服务发现、注册中心 | `scene-discovery.md` |
| `[Collectible]`、`IAssemblyLifecycle`、程序集注册 | `assembly.md` |
| 源码生成条件、`FANTASY00x` 编译错误、Native AOT | `source-generator.md` |
| 热重载 | `hot-reload.md` |

## 5. 典型流程：加一个客户端请求

这是最常见的改动，涉及好几篇文档，按这个顺序做不会漏：

1. **定义协议**（`protocol.md`）：在 `Outer/` 对应 Scene 的 `.proto` 里加 `// IRequest,响应名` 的请求和 `// IResponse` 的响应；不要自己声明 `ErrorCode`。如果处理时要找别的 Scene，再在 `Inner/` 加内网协议，归属写两端。
2. **导出**（`protocol-export.md`）：按项目的导出命令重新导出，客户端和服务器都更新；`.Cache` 一起提交。
3. **服务器处理器**（`message-handler.md`）：`[Message("Gate")]` + 直接继承 `MessageRPC<请求, 响应>`，放进已初始化的程序集。
4. **客户端调用**（`session.md`）：用生成的扩展方法 `await session.请求名(字段...)`，检查 `response.ErrorCode`，用完 `Dispose`。
5. **验证**：构建两端，启动服务器看日志，客户端调一次。

## 6. 验证

改完代码至少构建一次；能运行时启动服务器，用日志判断：

- `Process:N Startup Complete SceneCount:M`：启动成功；HTTP Scene 要另外等到 `HTTPServer Listen`。
- `Found Unhandled Message`：协议认识但没处理器（见第 3 节）。服务器上会断开连接；客户端上只是警告，表示这条推送既没有处理器也没有 `session.On` 监听。
- `... is not a registered Entity type ...`：实体类型不满足注册条件或程序集没初始化。
- `HTTPServer 启动失败`、`Database unreachable`：这两类失败不会让进程退出，只有日志。
- 编译报 `FANTASY001` ~ `FANTASY004`：实体序列化 / 数据库标注有问题，见 `source-generator.md`。
