<div align="center">

<img src="Packages/Server/Fantasy-Next.Server/icon.png" width="104" height="104" alt="Fantasy-Next 项目标志" />

# Fantasy-Next

**为 AI 辅助开发设计的 C# 分布式游戏服务器框架**

单线程 Scene · 编译期零反射注册 · 一份协议生成两端代码 · 跨地图无缝传送

[![.NET 10 / 11](https://img.shields.io/badge/.NET-10.0%20%7C%2011.0-512BD4.svg)](Docs/00-Installation/01-Package.md)
[![Unity 2022.3.62+](https://img.shields.io/badge/Unity-2022.3.62+-black.svg)](Docs/01-Startup/03-Unity.md)
[![Native AOT](https://img.shields.io/badge/Native%20AOT-ready-orange.svg)](Docs/05-Advanced/03-SourceGenerator.md#5-native-aot)
[![MIT](https://img.shields.io/badge/license-MIT-blue.svg)](Packages/Client/Unity/LICENSE.md)

**[🚀 快速开始](#-快速开始)　·　[🤖 AI 开发](#-用-ai-开发)　·　[🧪 示例项目](#-示例项目)　·　[📖 完整文档](Docs/README.md)**

</div>

---

Fantasy-Next 是 [Fantasy](https://github.com/qq362946/Fantasy) 的新一代版本。服务器按职责拆成 **Scene**：Gate 接入玩家，Map 管理地图，Chat 处理聊天。每个 Scene 在自己的线程上运行，开发时可以把它们放在一个进程里，上线时再按配置分布到多台机器。

客户端可选 **Unity** 或 **.NET**。如果你习惯和 AI 一起写代码，仓库里也准备了四个官方 Skills，覆盖从搭建项目到新增消息的开发流程。

## 🚀 快速开始

### 先体验一次跨地图传送

在仓库根目录打开两个终端。先启动服务器，等 Gate 开始监听，再运行客户端：

```bash
# 终端 1 · 启动 Gate 和 Map
cd Demo/DotNet/Server && dotnet run
```

```bash
# 终端 2 · 运行请求响应、推送、漫游和传送等示例
cd Demo/DotNet/Client && dotnet run
```

想专看传送？在客户端目录执行 `dotnet run -- 9 10`。例子 10 会在传送途中再发消息，并检查这些消息是否按发送顺序到达新地图。[示例说明与源码对照](Demo/DotNet/README.md)

### 接入自己的项目

| 项目 | 安装 | 下一步 |
| --- | --- | --- |
| 服务器 · .NET 10 / 11 | `dotnet add package Fantasy-Next.Server` | [启动服务器](Docs/01-Startup/01-Server.md) |
| .NET 客户端 · 控制台、机器人、压测工具 | `dotnet add package Fantasy-Next.DotNet` | [连接 Gate](Docs/01-Startup/02-DotNetClient.md) |
| Unity 客户端 · 2022.3.62f1+ | 通过 OpenUPM 安装 `com.fantasy.unity` | [接入 Unity](Docs/01-Startup/03-Unity.md) |

服务器和客户端分别在各自的项目中安装。服务器入口只需初始化业务程序集，再启动 Host。以程序集名 `MyGame.Server` 为例：

```csharp
using Fantasy.Generated;

await new MyGame_Server_AssemblyInitializer().Initialize();
Fantasy.Host.Run(args);
```

首次构建服务器入口项目会生成默认的 `Fantasy.jsonc`。要调试框架本身，也可以直接引用源码。[包管理器安装](Docs/00-Installation/01-Package.md) · [源码安装](Docs/00-Installation/02-Source.md)

## 🤖 用 AI 开发

官方 Skills 把框架约定和真实用法交给 Claude Code、Codex、Cursor 或 GitHub Copilot。其中 `fantasy` 提供按任务索引的框架文档，`fantasy-setup` 负责搭建项目，`fantasy-add-message` 负责协议与处理器，`fantasy-unity` 负责 Unity 接入。

**第一次使用**，用 AI 编程助手打开本仓库，发送这句话：

> 请按本仓库 Plugins/fantasy/README.md 的说明，从本地安装四个 Fantasy Skills，然后帮我搭一个游戏服务器和一个 .NET 机器人客户端，用一次 RPC 验证连接。

**已经接入项目**，可以直接描述玩家操作和预期结果：

> 用 Fantasy 做一个每日签到。客户端点击签到后，由服务器判断今天是否签过；首次签到发 100 金币，重复签到返回业务错误码。

<details>
<summary><strong>📊 展开 AI Skills 实测结果 · 10 个任务，54 个检查项</strong></summary>

下面列出四个代表任务及全部任务的合计。每个任务在两种配置下各取一次运行结果，分数为通过项数 / 检查项数。

| 任务 | 使用 Skills | 未使用 Skills |
| --- | :---: | :---: |
| 从零搭服务器与 .NET 客户端 | 5 / 5 | 0 / 5 |
| Unity 客户端接入 | 5 / 5 | 1 / 5 |
| 处理 Gate → Map 请求的超时与断线 | 4 / 4 | 1 / 4 |
| 已接入漫游的项目中选择背包查询路由 | 6 / 6 | 5 / 6 |
| **全部 10 个任务** | **54 / 54** | **32 / 54** |

[查看评测任务与逐项记录](Plugins/fantasy-workspace/)

</details>

[AI Skills 安装与使用说明](Plugins/fantasy/README.md)

## 🗺️ 一个玩家请求怎样到达地图

```mermaid
flowchart LR
    Client["Unity / .NET 客户端"] -->|"TCP · KCP · WebSocket"| Gate["Gate 接入"]
    Gate -->|"漫游消息"| MapA["地图 A"]
    Gate -->|"传送完成后的消息"| MapB["地图 B"]
    MapA -.->|"Terminus.Transfer"| MapB
```

**登录后**，Gate 为玩家打开到地图 A 的漫游路由。客户端始终通过同一个 Session 发请求，Gate 根据路由找到玩家所在的地图。

**切换地图时**，地图 A 调用 `Terminus.Transfer`。传送期间到达 Gate 的漫游消息会排队，路由切换完成后按顺序发往地图 B。[漫游路由与传送](Docs/03-Networking/06-Roaming.md)

**地图内部**，消息、定时器和异步回调都在所属 Scene 的线程上执行。可以在 `SceneLifecycle.OnCreate` 中加载地图数据，框架会等它完成后再开始监听。Gate 或其他 Scene 主动调用 Map 时使用 `PeerMessenger`，同进程直接投递，跨进程走 TCP。[Scene 生命周期](Docs/02-Server/03-SceneAndLifecycle.md) · [服务器间通信](Docs/03-Networking/05-InnerMessaging.md)

## 📡 从一份协议到一次 RPC

以 .NET 示例里的回显请求为例。在 `Gate.proto` 中声明请求、响应和处理它们的 Scene：

```protobuf
option (NetworkProtocol) = "Gate";

message C2G_TestRequest // IRequest,G2C_TestResponse
{
    string Tag = 1;
}
message G2C_TestResponse // IResponse
{
    string Tag = 1;
}
```

用 ProtocolExport 导出后，客户端的 Session 就有了同名方法。示例 Gate 收到 `echo:` 命令后，把后面的文字填入响应：

```csharp
using var response = await session.C2G_TestRequest("echo:你好 Fantasy");
Console.WriteLine(response.Tag); // 你好 Fantasy
```

服务器处理器继承 `MessageRPC<C2G_TestRequest, G2C_TestResponse>`，并用 `[Message("Gate")]` 标明归属。注册代码在编译期生成；客户端的 `using` 在读完响应后将它归还对象池。

[协议定义](Tools/ProtocolExport/NetworkProtocol/Outer/Gate.proto) · [导出工具用法](Docs/03-Networking/02-ProtocolExport.md) · [Gate 处理器源码](Demo/DotNet/Server/Handler/Outer/C2G_TestRequestHandler.cs)

## 🧪 示例项目

- **[.NET 全流程示例](Demo/DotNet/README.md)**　服务器和控制台客户端成对运行，从最小 RPC 到跨地图传送，每个例子都列出了对应的两端源码。
- **[Unity 客户端与配套服务器](Demo/Unity/)**　在 Unity 工程里查看初始化、连接和推送处理。WebGL 通过 WebSocket 接入。
- **[HTTP 服务](Demo/Http/README.md)**　直接用浏览器或 curl 访问 ASP.NET Core 控制器，查看 GET / POST、参数校验、CORS，以及如何在 Scene 线程上访问游戏数据。

### 按开发任务找文档

| 想做什么 | 从这里开始 |
| --- | --- |
| 配置 Gate、Map 和多个进程 | [Fantasy.jsonc 配置](Docs/02-Server/01-Configuration.md) · [命令行与部署](Docs/02-Server/02-CommandLine.md) · [服务发现](Docs/05-Advanced/01-SceneDiscovery.md) |
| 给玩家推送消息，处理断线或超时 | [Session 与客户端通信](Docs/03-Networking/03-Session.md) · [消息处理器](Docs/03-Networking/04-MessageHandler.md) |
| 组织玩家、背包与持久化数据 | [Entity 与组件](Docs/04-CoreSystems/01-Entity.md) · [按 World 配置 MongoDB](Docs/02-Server/05-Database.md) |
| 热更新业务代码或发布 Native AOT | [热重载](Docs/05-Advanced/04-HotReload.md) · [源码生成与 AOT](Docs/05-Advanced/03-SourceGenerator.md#5-native-aot) |

[📖 完整文档与学习路径](Docs/README.md) · [🧪 按功能查看测试用例](Tests/)

<details>
<summary><strong>🔄 从上一代 Fantasy 迁移</strong></summary>

Fantasy-Next 的启动、配置和通信 API 都有调整，替换依赖时也需要迁移业务代码。

| 上一代 Fantasy | Fantasy-Next |
| --- | --- |
| XML 配置 `Fantasy.config` | `Fantasy.jsonc` 配合 Schema 补全，Scene 列表在配置中预先声明 |
| `Entry.Start(...)` | 初始化生成的 `AssemblyInitializer`，再调用 `Host.Run(args)` |
| `OnCreateScene` 事件 | `SceneLifecycle.OnCreate` 在监听前完成，`OnDestroy` 用于关闭时收尾 |
| Address 消息、SphereEvent | Scene 通过 `PeerMessenger` 投递内网消息，使用 `Peer` / `PeerRPC` 处理 |
| Control Center 服务发现 | 默认从配置发现 Scene，可通过 `ISceneDiscovery` 接入注册中心 |

</details>

---

## 💬 社区与致谢

QQ 讨论群 **569888673**　·　[GitHub Issues](https://github.com/qq362946/Fantasy/issues)　·　[B 站视频教程](https://space.bilibili.com/382126312)　·　[联系邮箱](mailto:362946@qq.com)

感谢所有为 Fantasy 贡献代码、示例与文档的开发者。

[![Fantasy 贡献者](https://contrib.rocks/image?repo=qq362946/Fantasy)](https://github.com/qq362946/Fantasy/graphs/contributors)

项目使用或参考了 [MemoryPack](https://github.com/Cysharp/MemoryPack)、[LightProto](https://github.com/dameng324/LightProto)、[MongoDB C# Driver](https://github.com/mongodb/mongo-csharp-driver)、[System.CommandLine](https://github.com/dotnet/command-line-api) 和 [Avalonia](https://github.com/AvaloniaUI/Avalonia)。
