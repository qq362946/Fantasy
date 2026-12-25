# Fantasy-Next 使用指南

欢迎使用 Fantasy-Next！本指南按**学习路径**和**功能模块**组织，先把框架装进你的项目并启动起来，再逐步掌握配置、网络通信、核心系统和进阶特性。

> 📌 文档中出现的类型、方法、配置字段和命令行参数均以仓库源码为准。示例大多改写自 [`Demo/`](../Demo/)，可以对照着运行。

---

## 📚 文档结构

| 部分 | 目录 | 内容 |
|------|------|------|
| 🚀 安装 | [00-Installation](00-Installation/) | 包一览与安装（NuGet / OpenUPM）、源码安装，各附 AI 安装提示词 |
| ▶️ 启动 | [01-Startup](01-Startup/) | 用默认配置启动服务器、.NET 客户端、Unity 客户端 |
| 🖥️ 服务器 | [02-Server](02-Server/) | 配置、启动、Scene 生命周期、日志、数据库 |
| 🌐 网络通信 | [03-Networking](03-Networking/) | 协议、Session、消息处理器、服务器间通信、漫游、HTTP |
| 🧩 核心系统 | [04-CoreSystems](04-CoreSystems/) | Entity、事件、定时器、FTask、协程锁、对象池、Unity 客户端的实体系统 |
| 🚧 进阶主题 | [05-Advanced](05-Advanced/) | 服务发现、程序集、源码生成器、热重载、Native AOT |

---

### 🚀 [00-Installation](00-Installation/) - 安装

两篇文末都有可直接交给 AI 编程助手的安装提示词。

- ✅ [01-Package.md](00-Installation/01-Package.md) - 通过包管理器安装：各包的名字、用途与要求；NuGet 安装服务器和 .NET 客户端，OpenUPM 安装 Unity 客户端
- ✅ [02-Source.md](00-Installation/02-Source.md) - 通过源码安装：`ProjectReference` 与 Unity 本地路径引用，便于调试和修改框架

---

### ▶️ [01-Startup](01-Startup/) - 启动

装好之后先跑起来。每篇给出一个默认例子并解释为什么这样写，细节再链接到后面的章节。

- ✅ [01-Server.md](01-Startup/01-Server.md) - 启动服务器：入口代码、默认 `Fantasy.jsonc` 解读、启动日志、部署时的启动方式
- ✅ [02-DotNetClient.md](01-Startup/02-DotNetClient.md) - 启动 .NET 客户端：`Client.Run`、连接 Gate
- ✅ [03-Unity.md](01-Startup/03-Unity.md) - 启动 Unity 客户端：`Client.Start`、挂到场景并连接

---

### 🖥️ [02-Server](02-Server/) - 服务器开发

从配置到启动，从 Scene 到数据库，服务器端开发的基础设施。

- ✅ [01-Configuration.md](02-Server/01-Configuration.md) - `Fantasy.jsonc` 配置详解
  - 文件与加载规则，带注释的全部字段
  - Id 与端口规则，环境变量 `${NAME}`
  - 多机多进程部署示例，在代码里读取配置，启动报错

- ✅ [02-CommandLine.md](02-Server/02-CommandLine.md) - 命令行参数与部署
  - 命令行参数：`--runtimeMode`、`--pid`、`--startupGroup`、`--config`、`--discovery`
  - 启动哪些进程，开发 / 生产环境启动
  - 优雅关闭、处理 SIGTERM、退出码

- ✅ [03-SceneAndLifecycle.md](02-Server/03-SceneAndLifecycle.md) - Scene 与生命周期
  - Scene 从配置来（不支持运行时新增 Scene）
  - 线程模型：每个 Scene 单线程运行
  - `SceneLifecycle`：`OnCreate` 在开始监听前完成，`OnDestroy` 在释放时最先执行
  - 常用成员：基本信息、组件、实体表、调度器

- ✅ [04-Logging.md](02-Server/04-Logging.md) - 日志系统
  - 写日志：各级别、调用栈、异常
  - 实现 `ILog` 接入自定义日志（以 Serilog 为例）
  - HTTP 服务的日志转发
  - 客户端的日志

- ✅ [05-Database.md](02-Server/05-Database.md) - 数据库（MongoDB）
  - 按 World 配置数据库，在 Scene 中拿到数据库
  - `[EntitySerialize(Database = true)]` 让实体可以保存
  - `IDatabase` 按 Id 增删改查，`MongoDatabase` 按条件查询
  - 分表 `[SeparateTable]`，`MongoDatabaseLifecycle` 自定义 MongoClient

---

### 🌐 [03-Networking](03-Networking/) - 网络通信

客户端与服务器、服务器与服务器之间的通信机制，是 Fantasy-Next 开发的核心技能。

- ✅ [01-Protocol.md](03-Networking/01-Protocol.md) - 网络协议定义
  - 网络协议是什么：客户端与服务器、服务器与服务器之间沟通的语言
  - Outer 与 Inner 两种协议，协议目录结构
  - 消息与接口、`option (NetworkProtocol)` 归属声明
  - 字段类型、枚举、`RoamingType.conf`

- ✅ [02-ProtocolExport.md](03-Networking/02-ProtocolExport.md) - 协议导出工具
  - ProtocolExport 命令行导出，生成的文件
  - OpCode 与缓存文件
  - 使用生成的代码：客户端扩展方法、服务器处理器
  - ProtocolEditor 可视化编辑器

- ✅ [03-Session.md](03-Networking/03-Session.md) - Session 与客户端通信
  - 选择协议：TCP / KCP / WebSocket / HTTP
  - 服务器端 Session：推送、广播、连接状态、断线处理
  - 心跳与空闲超时
  - 客户端 Session：`Send` / `Call`、线程、`Disconnected` 断线事件，Unity 差异

- ✅ [04-MessageHandler.md](03-Networking/04-MessageHandler.md) - 消息处理器（服务器端）
  - 选基类与通用规则，`[Message]` 特性
  - 外网：`Message<T>`、`MessageRPC<TRequest, TResponse>`
  - 内网：`Peer` 与 `PeerRPC`；漫游：`Roaming` 与 `RoamingRPC`
  - 错误码与异常，缺处理器会断开连接

- ✅ [05-InnerMessaging.md](03-Networking/05-InnerMessaging.md) - 服务器间通信（PeerMessenger）
  - 内网协议的归属：两端都要写进 `option (NetworkProtocol)`
  - 找到目标 peerId，`Send` 与 `Call`
  - 超时、断线与错误处理，本地投递与 TCP

- ✅ [06-Roaming.md](03-Networking/06-Roaming.md) - 漫游与传送
  - 漫游是什么：roamingId、roamingType、RoamingContext、Terminus
  - Gate 打开路由（`BindRoaming`、`OpenRoute`），断线重连与顶号
  - 目标 Scene 处理消息与推送，`TerminusLifecycle` 与 `BindEntity`
  - `Terminus.Transfer` 传送，`RoamingLifecycle` 处理路由损坏
  - 服务器内部发给玩家，`roaming` 配置与错误码

- ✅ [07-Http.md](03-Networking/07-Http.md) - HTTP 服务
  - 配置 Web Scene，启动时机
  - 编写 ASP.NET Core 控制器，Action 在 Scene 线程上执行
  - `HttpLifecycle`：注册服务与中间件
  - 从 Web 调用其他 Scene，热重载、日志与关闭

- ✅ [08-ClientMessage.md](03-Networking/08-ClientMessage.md) - 客户端接收服务器推送
  - 两种方式怎么选：`Message<T>` 处理器、`session.On<T>` 监听
  - `session.On` / `session.Off` 的用法，Unity 与 .NET 的例子
  - 两种方式同时存在时的顺序，线程，断线重连后重新注册
  - 没有人处理的消息只记警告，常见问题

- [09-Broadcast.md](03-Networking/09-Broadcast.md) - 服务端广播与单向投递
  - Session 广播、Peer 通知、按 Gate 分组的漫游推送、绑定原连接和逐人校验

---

### 🧩 [04-CoreSystems](04-CoreSystems/) - 核心系统

业务逻辑的组织方式和常用基础设施。

- ✅ [01-Entity.md](04-CoreSystems/01-Entity.md) - Entity 实体与组件
  - 可选：不学也能使用框架，用到 Scene / Session 组件、数据库、传送时再看
  - 定义、创建与销毁实体，组件
  - 实体 Id 与 PeerId，`EntityReference` 安全引用
  - 生命周期系统：`AwakeSystem`、`UpdateSystem`、`DestroySystem` 等
  - 序列化：`[EntitySerialize]`

- ✅ [02-Event.md](04-CoreSystems/02-Event.md) - 事件系统
  - 定义事件、写处理器、发布，`Publish` 与 `PublishAsync` 两条通道
  - `[Event]` 特性与处理器规则，执行规则
  - 用实体做事件数据，热重载

- ✅ [03-EventAwaiter.md](04-CoreSystems/03-EventAwaiter.md) - EventAwaiter
  - 在异步流程中等待某件事：`Wait` / `Notify`，超时与取消
  - 广播、不缓存等规则，等某一个对象
  - 和事件系统怎么选

- ✅ [04-Timer.md](04-CoreSystems/04-Timer.md) - 定时器
  - 异步等待：`WaitAsync` / `WaitTillAsync`
  - 一次性定时器 `OnceTimer` / `OnceTillTimer`，重复定时器 `RepeatedTimer`
  - 事件型定时器 `OnceTimer<T>` / `RepeatedTimer<T>`，取消定时器 `Remove`
  - 绝对时间与 `TimerNow`，运行机制，Scene 关闭时的行为
  - 实体上的定时器，客户端的定时器

- ✅ [05-FTask.md](04-CoreSystems/05-FTask.md) - FTask 异步
  - FTask 用法与 `Task` 的区别，手动完成 `Create` + `SetResult`
  - `Coroutine()`：启动但不等待；`WaitAll` / `WaitAny`
  - `FCancellationToken` 取消等待

- ✅ [06-CoroutineLock.md](04-CoreSystems/06-CoroutineLock.md) - 协程锁
  - 为什么单线程也需要锁，`WaitCoroutineLock` 的用法和行为
  - `ReleaseCoroutineLock`，独立的协程锁对象

- ✅ [07-ObjectPool.md](04-CoreSystems/07-ObjectPool.md) - 对象池与内存
  - `ObjectPool<T>`、`ObjectRuntimeTypePool`，线程模型
  - 池化集合 `PooledList` 等，集合池 `ListPool` 等，`OneToManyList`
  - 框架中的池化对象，客户端差异

- ✅ [08-UnityEntity.md](04-CoreSystems/08-UnityEntity.md) - Unity 客户端的实体系统
  - 可选的单独包 `com.fantasy.next.unity.entitas`，和网络无关
  - 安装与 `FANTASY` 编译符号，`Scene.Create()`，实体、组件、`EntityReference`
  - 生命周期系统：`AwakeSystem`、`UpdateSystem`、`LateUpdateSystem`、`FixedUpdateSystem`、`DestroySystem`
  - 运行时面板，热更程序集手动注册，和服务器实体系统的区别

---

### 🚧 [05-Advanced](05-Advanced/) - 进阶主题

- ✅ [01-SceneDiscovery.md](05-Advanced/01-SceneDiscovery.md) - 服务发现
  - 配置表模式与注册中心模式，入门可跳过
  - `discovery` 配置节与 `Host.AddSceneDiscovery`
  - `SceneDirectory` 查找 Scene，`SceneDiscoveryLifecycle` 上线与下线通知
  - 实现 `ISceneDiscovery`，生产级实现要点（以 Consul 为例）

- ✅ [02-Assembly.md](05-Advanced/02-Assembly.md) - 程序集
  - 初始化程序集：`Initialize` / `Unregister`
  - `[Collectible]` 按基类收集类型
  - `IAssemblyLifecycle`：跟随程序集加载和卸载，客户端

- ✅ [03-SourceGenerator.md](05-Advanced/03-SourceGenerator.md) - 源码生成器
  - 生成条件、生成了什么，编译期报错 `FANTASY001` ~ `004`
  - 禁用源码生成，Native AOT

- ✅ [04-HotReload.md](05-Advanced/04-HotReload.md) - 热重载
  - 原理与加载器，项目结构与代码划分
  - 各部分在热重载时的表现，限制

---

## 🧭 推荐学习路径

### 服务器开发者 🖥️

1. [通过包管理器安装](00-Installation/01-Package.md) —— 用 NuGet 接入，需要改框架时看 [通过源码安装](00-Installation/02-Source.md)
2. [启动服务器](01-Startup/01-Server.md) —— 用默认配置跑起来
3. [Fantasy.jsonc 配置详解](02-Server/01-Configuration.md) → [命令行参数与部署](02-Server/02-CommandLine.md)
4. [Scene 与生命周期](02-Server/03-SceneAndLifecycle.md) —— 理解单线程 Scene 模型
5. [网络协议定义](03-Networking/01-Protocol.md) → [协议导出工具](03-Networking/02-ProtocolExport.md) → [消息处理器](03-Networking/04-MessageHandler.md)
6. [Entity 实体与组件](04-CoreSystems/01-Entity.md)（可跳过）→ [FTask 异步](04-CoreSystems/05-FTask.md) → [协程锁](04-CoreSystems/06-CoroutineLock.md) → [定时器](04-CoreSystems/04-Timer.md)
7. [服务器间通信](03-Networking/05-InnerMessaging.md) → [漫游与传送](03-Networking/06-Roaming.md)
8. [数据库](02-Server/05-Database.md)、[HTTP 服务](03-Networking/07-Http.md)、[服务发现](05-Advanced/01-SceneDiscovery.md) 按需阅读

### 客户端开发者 📱

1. [通过包管理器安装](00-Installation/01-Package.md)（.NET 客户端）或 [通过包管理器安装 · Unity 客户端](00-Installation/01-Package.md#unity-客户端)
2. [启动 .NET 客户端](01-Startup/02-DotNetClient.md) 或 [启动 Unity 客户端](01-Startup/03-Unity.md)
3. [网络协议定义](03-Networking/01-Protocol.md)、[协议导出工具](03-Networking/02-ProtocolExport.md) —— 只需关注 Outer 协议和客户端导出
4. [Session 与客户端通信](03-Networking/03-Session.md) —— 连接、心跳、断线
5. [客户端接收服务器推送](03-Networking/08-ClientMessage.md) —— `Message<T>` 处理器、`session.On<T>` 监听、统一监听收发消息
6. [定时器](04-CoreSystems/04-Timer.md)、[日志系统](02-Server/04-Logging.md) 中的客户端小节
7. Unity 里想用实体、组件、系统组织逻辑时，读 [Unity 客户端的实体系统](04-CoreSystems/08-UnityEntity.md)（可跳过）

### 全栈开发者 🌐

1. [通过包管理器安装](00-Installation/01-Package.md) 服务器和 .NET 客户端，按 [启动服务器](01-Startup/01-Server.md) → [启动 .NET 客户端](01-Startup/02-DotNetClient.md) 跑通端到端
2. [配置](02-Server/01-Configuration.md) → [命令行与部署](02-Server/02-CommandLine.md) → [Scene 与生命周期](02-Server/03-SceneAndLifecycle.md)
3. [协议](03-Networking/01-Protocol.md) → [导出工具](03-Networking/02-ProtocolExport.md) → [Session](03-Networking/03-Session.md) → [消息处理器](03-Networking/04-MessageHandler.md) → [客户端接收服务器推送](03-Networking/08-ClientMessage.md)
4. [核心系统](04-CoreSystems/) 前七篇（第八篇是 Unity 客户端的实体系统，用到 Unity 时再看）
5. [服务器间通信](03-Networking/05-InnerMessaging.md) → [漫游与传送](03-Networking/06-Roaming.md)
6. 需要 Unity 时再读 [通过包管理器安装 · Unity 客户端](00-Installation/01-Package.md#unity-客户端)
7. [进阶主题](05-Advanced/)：服务发现、热重载、Native AOT

---

## 🛠️ 贡献指南

如果你想为文档做出贡献，请遵循以下规范：

- ✅ 每个类型、方法、配置字段都先在源码中确认，签名保持一致
- ✅ 提供完整的代码示例（含 `using` 与类声明），优先改写自 `Demo/` 和 `Tests/`
- ✅ 包含注意事项、最佳实践与常见问题
- ✅ 文档内链接使用相对路径，引用源码时给出相对仓库根的路径

### 文档命名规范

- **安装**：`00-Installation/XX-文档名.md`
- **启动**：`01-Startup/XX-文档名.md`
- **服务器**：`02-Server/XX-文档名.md`
- **网络通信**：`03-Networking/XX-文档名.md`
- **核心系统**：`04-CoreSystems/XX-文档名.md`
- **进阶主题**：`05-Advanced/XX-文档名.md`

---

## 🔗 相关资源

- **项目主页**：[README](../README.md)
- **GitHub**：https://github.com/qq362946/Fantasy
- **问题反馈**：https://github.com/qq362946/Fantasy/issues
