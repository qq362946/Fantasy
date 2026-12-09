<div align="center">

<img src="Packages/Server/Fantasy-Next.Server/icon.png" width="104" height="104" alt="Fantasy-Next 项目标志" />

# Fantasy-Next

**🤖 最适合 AI 开发的 C# 游戏网络框架**

**🎮 新一代分布式游戏服务器框架 —— 单线程 Scene、源码生成零反射、多协议、漫游与无缝传送**

[![License](https://img.shields.io/badge/license-MIT-blue.svg)](Packages/Client/Unity/LICENSE.md)
[![.NET](https://img.shields.io/badge/.NET-10.0%20%7C%2011.0-512BD4.svg)](https://dotnet.microsoft.com/)
[![C#](https://img.shields.io/badge/C%23-latest-239120.svg)](https://learn.microsoft.com/dotnet/csharp/)
[![Unity](https://img.shields.io/badge/Unity-2022.3.62+-black.svg)](https://unity.com/)
[![Native AOT](https://img.shields.io/badge/Native%20AOT-ready-orange.svg)](Docs/05-Advanced/03-SourceGenerator.md#5-native-aot)
[![AI Skills](https://img.shields.io/badge/AI%20Skills-Claude%20%7C%20Codex%20%7C%20Cursor%20%7C%20Copilot-8A2BE2.svg)](Plugins/fantasy/README.md)

**[📖 使用文档](Docs/README.md)** | **[🤖 AI 开发](#-为-ai-开发而生)** | **[🚀 安装](Docs/00-Installation/01-Package.md)** | **[🧪 示例项目](#-示例项目)** | **[💬 QQ 群: 569888673](#-社区与支持)**

**[框架发行版（Server / DotNet）](https://github.com/qq362946/Fantasy/releases?q=Fantasy-Next)** | **[协议工具下载（ProtocolEditor / ProtocolExport）](https://github.com/qq362946/Fantasy/releases?q=ProtocolExport)**

</div>

---

## ⭐ Fantasy-Next 是什么？

Fantasy-Next 是Fantasy的新一代版本：一个基于 **.NET 10 / 11** 的**零反射、高性能 C# 游戏服务器框架**。

目前配套 **.NET 客户端**与 **Unity 客户端**，根据情况会陆续增加其他平台支持如cocos。

服务器被划分为一个个 **Scene**（Gate、Map、Chat……），每个 Scene 在**自己的线程**上运行，业务代码像写单线程程序一样简单；协议、消息处理器、实体系统的注册代码全部由**源码生成器在编译期生成**，没有运行时反射扫描。

框架自带官方 **AI Skills**：装上之后，Claude Code、Codex、Cursor、GitHub Copilot 这些 AI 编程助手都按框架的真实规则写代码，**一句话就能安装框架、完成开发需求**。

---

## 🤖 为 AI 开发而生

用 AI 写游戏服务器，最常见的问题是 AI 凭记忆“猜” API：写出不存在的方法、或者看起来能跑、实际静默失效的代码。Fantasy-Next 从框架设计到配套工具，都在让 AI **写得对、改得少、错得早**：

| | 为什么适合 AI |
|---|---|
| 🧠 **官方 AI Skills** | 框架的思维模型、最容易写错的地方、28 篇按任务索引的文档，打包成 AI 能直接读的 Skills。AI 写代码前先查规则，不再凭记忆猜 |
| 🧵 **单线程 Scene** | 每个 Scene 一条线程，`await` 后回到原线程。AI 不用处理锁和线程切换，最难排查的并发 bug 从根上少了一大类 |
| 📡 **一份 .proto，两端生成** | AI 只要写协议和处理器，客户端的调用方法由导出工具生成，改动范围小、两端不会对不上 |
| ⚡ **编译期发现错误** | 注册代码由源码生成器生成，标注写错时编译直接报 `FANTASY00x`，问题在 AI 交付之前就暴露 |
| 📝 **文档自带提示词** | 安装文档末尾附有现成的提示词，复制给 AI 就能完成安装、配置与升级 |

### 📊 实测：装上 Skills 前后

在 10 个真实开发任务上对比同一个 AI 模型（每个任务跑 1 次，逐项核对代码）：

| 任务 | 装了 Skills | 没装 Skills |
|------|:-----------:|:-----------:|
| 从零搭服务器 + .NET 客户端 | ✅ 5 / 5 | ❌ 0 / 5 |
| Unity 客户端接入 | ✅ 5 / 5 | ❌ 1 / 5 |
| Gate 调 Map 的内网请求（超时、断线处理） | ✅ 4 / 4 | ❌ 1 / 4 |
| 背包查询（漫游还是 Gate 转发） | ✅ 6 / 6 | ⚠️ 3 / 6 |
| **全部 10 个任务合计** | **✅ 54 / 54** | **32 / 54** |

---

## ⚡ 用 AI 一句话开始

### 第一步：安装 AI Skills（只需一次）

把这句话发给你的 AI 编程助手：

```text
按照 https://github.com/qq362946/Fantasy/blob/main/Plugins/fantasy/README.md 里的说明，帮我安装 Fantasy 的 AI skills。
```

AI 会下载 4 个 Skills 并装到它自己的 skills 目录。也可以手动安装，见 [AI Skills 安装说明](Plugins/fantasy/README.md)。

| Skill | 负责什么 |
|-------|----------|
| `fantasy` | 核心知识：思维模型、易错点、按任务索引的文档 |
| `fantasy-setup` | 搭建项目：安装包、写入口、协议目录、跑通连接 |
| `fantasy-add-message` | 新增消息：协议 → 导出 → 两端处理器 → 发送方 |
| `fantasy-unity` | Unity 客户端：安装、程序集注册、连接、推送、WebGL、实体系统 |

### 第二步：一句话安装框架

```text
用 Fantasy 帮我搭一个游戏服务器，再加一个 .NET 机器人客户端，能连上就行。
```

AI 会建项目、装 `Fantasy-Next.Server` / `Fantasy-Next.DotNet`、写好入口和初始化、搭好协议目录和导出脚本，最后告诉你还有哪些步骤要你自己做。已有项目也一样：“把 Fantasy 接到我现在的解决方案里”。

### 第三步：一句话完成开发需求

直接描述你要的功能，不用告诉 AI 该用哪个 API：

| 你说 | AI 会做什么 |
|------|-------------|
| “用 Fantasy 做一个每日签到：客户端点签到，服务器校验今天签过没有，然后发 100 金币” | 写协议、导出、写 Gate 处理器和客户端调用，业务失败用错误码返回 |
| “背包数据在 Map 上，客户端要能查询自己的背包” | 先看项目有没有接入漫游，给出“漫游”和“Gate 转发”两种做法和建议，再按你的选择写完整 |
| “Unity 客户端接入服务器，收到被踢下线的推送就回到登录界面” | 改 `manifest.json` 和 `.asmdef`、写启动和连接代码、写推送处理器，并告诉你要在编辑器里点哪里 |
| “客户端发消息服务器没反应，日志里有 Found Unhandled Message” | 按框架的排查表对照：处理器标注、Scene 名大小写、协议归属、程序集初始化 |

---

## ✨ 核心特点

🤖 **AI Skills 开箱即用** · ⚡ **源码生成零反射** · 🧵 **单线程 Scene 模型** · 🌐 **TCP / KCP / WebSocket / HTTP**
🧳 **漫游路由 + Terminus 无缝传送** · 🧩 **Entity 组件化** · 🗄️ **MongoDB** · 🔍 **可插拔服务发现** · 🔥 **热重载** · 🚀 **Native AOT**

## 🎯 适用场景

- 🏰 **MMORPG** —— Gate + 多 Map 分布式架构，玩家在 Map 之间传送时消息排队不丢
- ⚔️ **实时对战** —— KCP 低延迟可靠 UDP，Scene 单线程免锁
- 🎲 **回合制 / 卡牌** —— 可靠的 TCP / WebSocket 通信，MongoDB 按 World 持久化
- 🌐 **H5 / 小游戏** —— WebSocket 协议，Unity WebGL 直接可用
- 🛠️ **GM 后台 / 运营接口** —— 基于 ASP.NET Core 的 HTTP Scene，控制器直接访问游戏数据
- 🤖 **机器人 / 压测工具** —— `Fantasy-Next.DotNet` 控制台客户端

## 🌐 多协议支持

在 `Fantasy.jsonc` 中为 Scene 写上 `outer`，它就对客户端开放；协议只是一行配置：

| 协议 | 配置值 | 适用 |
|------|--------|------|
| 🔌 **TCP** | `"TCP"` | 最常用，可靠有序；服务器之间的内网通信也使用 TCP |
| ⚡ **KCP** | `"KCP"` | 可靠 UDP，延迟更低，适合动作 / 对战类游戏 |
| 🌍 **WebSocket** | `"WebSocket"` | 浏览器、小游戏、Unity WebGL；支持 `wss://` 反向代理 |
| 🌐 **HTTP** | `"HTTP"` | 基于 ASP.NET Core 的 Web 接口，GM 工具、运营后台 |

```jsonc
"scenes": [
  { "id": 1, "world": 1, "type": "Gate", "innerPort": 10001, "outer": { "protocol": "TCP", "port": 20000 } },
  { "id": 2, "world": 1, "type": "Map",  "innerPort": 10002 },
  { "id": 5, "world": 1, "type": "Web",  "innerPort": 10005, "outer": { "protocol": "HTTP", "port": 20001 } }
]
```

👉 [Session 与客户端通信](Docs/03-Networking/03-Session.md) · [Fantasy.jsonc 配置详解](Docs/02-Server/01-Configuration.md)

---

## 💎 核心优势

### 📡 一份 .proto，两端都是一行调用

协议写在 `.proto` 里，由 [ProtocolExport](Tools/ProtocolExport/) 同时导出服务器和客户端代码，并为每条消息生成 `Session` 扩展方法：

```protobuf
// Tools/ProtocolExport/NetworkProtocol/Outer/Gate.proto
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

```csharp
// 客户端：连接、发起 RPC、拿到响应。用完的响应 Dispose 归还对象池。
var session = await Session.Connect("127.0.0.1:20000", NetworkProtocolType.TCP);
using var response = await session.C2G_TestRequest("echo:你好 Fantasy");
Console.WriteLine(response.Tag);
```

👉 [网络协议定义](Docs/03-Networking/01-Protocol.md) · [协议导出工具](Docs/03-Networking/02-ProtocolExport.md)

### ⚡ 零反射：处理器由源码生成器自动注册

继承处理器基类、标上 `[Message("Scene类型")]` 即可，注册代码在编译期生成，对 Native AOT 友好：

```csharp
using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Handler;

[Message("Gate")]
public sealed class C2G_TestRequestHandler : MessageRPC<C2G_TestRequest, G2C_TestResponse>
{
    protected override async FTask Run(Session session, C2G_TestRequest request, G2C_TestResponse response, Action reply)
    {
        response.Tag = request.Tag;   // 方法返回后框架自动回复
        await FTask.CompletedTask;
    }
}
```

👉 [消息处理器](Docs/03-Networking/04-MessageHandler.md) · [源码生成器](Docs/05-Advanced/03-SourceGenerator.md) · [热重载](Docs/05-Advanced/04-HotReload.md)

### 🧵 单线程 Scene + SceneLifecycle：数据就绪后才对外服务

每个 Scene 在自己的线程上执行消息、定时器和 `await` 之后的代码，业务代码无需加锁。`SceneLifecycle.OnCreate` 在 Scene **开始监听之前**被等待完成，`OnDestroy` 在 Scene 释放时**最先**执行：

```csharp
using Fantasy.Assembly;
using Fantasy.Tasks;

namespace Fantasy.Handler;

[Collectible("Map")]
public sealed class MapSceneLifecycle : SceneLifecycle
{
    protected override async FTask OnCreate(Scene scene)
    {
        // 加载完成之前 Map 收不到任何消息
        await scene.WaitAsync(100);
        scene.AddComponent<MapState>().MapData = $"map data of Map {scene.SceneConfigId}";
    }

    protected override async FTask OnDestroy(Scene scene)
    {
        // 网络、定时器、数据库此时都还可用，适合保存数据
        Log.Debug($"[Map {scene.SceneConfigId}] 保存 {scene.GetComponent<MapState>()?.MapData}");
        await FTask.CompletedTask;
    }
}
```

👉 [Scene 与生命周期](Docs/02-Server/03-SceneAndLifecycle.md)

### 🖧 服务器间通信：PeerMessenger

Scene 之间用 `scene.PeerMessenger` 收发内网消息，同进程走本地通道，跨进程走 TCP，调用方式一致：

```csharp
// Gate 上：找到 Map，发一个内网请求。先查 ErrorCode，再取具体的响应类型
var mapPeerId = Config.Server.GetSceneBySceneType("Map")[0].PeerId;
var result = await session.Scene.PeerMessenger.Call(mapPeerId, new G2M_TestRequest { Tag = "ping" });
if (result.ErrorCode == 0 && result is M2G_TestResponse mapResponse) { /* ... */ }
```

```csharp
// Map 上：处理内网请求
[Message("Map")]
public sealed class G2M_TestRequestHandler : PeerRPC<Scene, G2M_TestRequest, M2G_TestResponse>
{
    protected override async FTask Run(Scene scene, G2M_TestRequest request, M2G_TestResponse response, Action reply)
    {
        response.Tag = $"{scene.SceneType}:{request.Tag}";
        await FTask.CompletedTask;
    }
}
```

👉 [服务器间通信（PeerMessenger）](Docs/03-Networking/05-InnerMessaging.md)

### 🧳 漫游与传送：客户端只连 Gate，消息自动到达玩家所在的 Map

Gate 为连接打开到 Map 的漫游路由后，客户端发出的漫游消息由 Gate 自动转发给 Map 上的 `Terminus`。`Terminus.Transfer` 把玩家传送到另一个 Map，**传送期间的消息在 Gate 排队，完成后按顺序发往新 Map，一条不丢**：

```protobuf
// Outer/Map.proto —— 消息绑定到 RoamingType.conf 里的 MapRoamingType
message C2M_TestRoamingRequest // IRoamingRequest,M2C_TestRoamingResponse,MapRoamingType
{
	string Tag = 1;
}
```

```csharp
// Gate：绑定漫游上下文并打开到 Map 的路由
var context = await session.BindRoaming(roamingId);
var mapPeerId = Config.Server.GetSceneBySceneType("Map")[0].PeerId;
var errorCode = await context.OpenRoute(RoamingType.MapRoamingType, mapPeerId);
```

```csharp
// Map：处理漫游请求，必要时传送到另一个 Map
[Message("Map")]
public sealed class C2M_TestRoamingRequestHandler : RoamingRPC<Terminus, C2M_TestRoamingRequest, M2C_TestRoamingResponse>
{
    protected override async FTask Run(Terminus terminus, C2M_TestRoamingRequest request, M2C_TestRoamingResponse response, Action reply)
    {
        if (request.Tag == "transfer")
        {
            var target = Config.Server.GetSceneBySceneType("Map").First(x => x.Id != terminus.Scene.SceneConfigId);
            response.ErrorCode = await terminus.Transfer(target.PeerId);
            return;
        }

        response.Tag = request.Tag;
    }
}
```

```csharp
// 客户端：与普通 RPC 完全一样，不需要知道 Map 在哪
using var response = await session.C2M_TestRoamingRequest("ping");
```

👉 [漫游（Roaming）与传送（Terminus）](Docs/03-Networking/06-Roaming.md)

### 🌐 HTTP 服务：原生 ASP.NET Core 控制器

写一个普通的 MVC 控制器，构造函数注入所属 `Scene`，Action 在 Scene 线程上执行，可以直接访问游戏数据：

```csharp
using Microsoft.AspNetCore.Mvc;

namespace Fantasy;

[ApiController]
[Route("api/demo")]
public sealed class DemoController(Scene scene) : ControllerBase
{
    [HttpGet("hello")]
    public object Hello()
    {
        return new { Message = "你好，这里是 Fantasy 的 HTTP 服务", scene.SceneType, scene.SceneConfigId };
    }
}
```

👉 [HTTP 服务](Docs/03-Networking/07-Http.md)

### 🧩 Entity 组件化：系统由 `[Entity]` 注册

Entity 是框架提供的一种可选开发方式，不用 Entity 也能使用框架的全部网络功能：

```csharp
using Fantasy.Entitas;

namespace MyGame.Model;

public sealed class Player : Entity
{
    public string Name;
    public int Level;
}

public sealed class BagComponent : Entity
{
    public int Capacity;
}
```

```csharp
using Fantasy.Entitas;
using MyGame.Model;

namespace MyGame.Systems;

[Entity]
public sealed class PlayerAwakeSystem : AwakeSystem<Player>
{
    protected override void Awake(Player self)
    {
        self.Level = 1;
        self.AddComponent<BagComponent>().Capacity = 40;
    }
}

// 业务代码：var player = Entity.Create<Player>(scene);
```

👉 [Entity 实体与组件](Docs/04-CoreSystems/01-Entity.md)

---

## 🔄 与 Fantasy（上一代）的主要区别

Fantasy-Next 不是 Fantasy 的增量升级，API 有较大变化，**不能直接替换引用**。主要差异：

| 方面 | Fantasy | Fantasy-Next |
|------|---------|--------------|
| 目标框架 | `net8.0` / `net9.0` / `net10.0` | 服务器与 .NET 客户端都是 `net10.0;net11.0` |
| 配置文件 | XML 格式的 `Fantasy.config` | JSONC 格式的 `Fantasy.jsonc`，附 `Fantasy.schema.json` 提供编辑器补全与校验，支持 `${环境变量}` |
| 启动入口 | `Entry.Start(...)` | `await new 程序集名_AssemblyInitializer().Initialize();` + `Host.Run(args)` |
| Scene 初始化 | `OnCreateScene` 事件 | `SceneLifecycle`：`OnCreate` 在开始监听前被等待，`OnDestroy` 在释放时最先执行 |
| 线程模型 | 多种 Scene 运行模式 | 每个 Scene 固定单线程运行，`await` 后回到所属 Scene 线程 |
| 服务器间通信 | Address 消息、SphereEvent | `scene.PeerMessenger` + `Peer` / `PeerRPC` 处理器 |
| 服务发现 | Control Center | 默认使用配置文件；通过 `Host.AddSceneDiscovery` 接入 `ISceneDiscovery` 实现，提供 Consul 参考实现 |
| AI 开发 | — | 官方 AI Skills，AI 按新版本的规则写代码，不会混入旧版本 API |

> 💡 Fantasy-Next 中 Scene 列表固定在 `Fantasy.jsonc` 里，不支持运行时新增 Scene。

---

## 🖥️ 平台支持

| 平台 | 状态 | 说明 |
|------|------|------|
| 🖥️ **Windows / 🐧 Linux / 🍎 macOS 服务器** | ✅ 支持 | `Fantasy-Next.Server`，.NET 10 / 11 |
| 🚀 **Native AOT** | ✅ 支持 | 见 [Native AOT](Docs/05-Advanced/03-SourceGenerator.md#5-native-aot) |
| 📟 **.NET 客户端** | ✅ 支持 | `Fantasy-Next.DotNet`，.NET 10 / 11：控制台、WPF、WinForms，机器人、压测、工具 |
| 🎮 **Unity** | ✅ 支持 | `com.fantasy.next.unity`，2022.3.62f1+，TCP / KCP / WebSocket，主线程回调，支持 IL2CPP |
| 🌐 **Unity WebGL (H5)** | ✅ 支持 | 使用 WebSocket 协议，https 页面需 `wss://` |
| 🤖 **AI 编程助手** | ✅ 支持 | Claude Code、Codex、Cursor、GitHub Copilot 等支持 Agent Skills 的工具，见 [AI Skills](Plugins/fantasy/README.md) |

---

## 📋 环境要求

| 组件 | 版本要求 | 说明 |
|------|----------|------|
| **.NET SDK** | 10.0+ | 服务器与 .NET 客户端的目标框架都是 `net10.0;net11.0`。[下载](https://dotnet.microsoft.com/download) |
| **Unity** | 2022.3.62f1+ | Unity 客户端（可选），依赖 `com.unity.nuget.newtonsoft-json` 3.2.1 |
| **MongoDB** | — | 可选；World 配置了 `connection` 才会连接，驱动为 `MongoDB.Driver` 3.14.1 |
| **IDE** | Rider / Visual Studio / VS Code | 编辑 `Fantasy.jsonc` 时可获得 Schema 补全 |

---

## 📁 仓库结构

```text
FantasyNext/
├── Packages/
│   ├── Server/
│   │   ├── Fantasy-Next.Server/            # 服务器框架（NuGet 包 Fantasy-Next.Server）
│   │   ├── Fantasy-Next.SourceGenerator/   # 服务器源码生成器
│   │   └── Config/                         # Fantasy.jsonc 默认配置与 Fantasy.schema.json
│   └── Client/
│       ├── DotNet/                         # .NET 客户端（NuGet 包 Fantasy-Next.DotNet）及其源码生成器
│       ├── Unity/                          # Unity 客户端（UPM 包 com.fantasy.next.unity）
│       └── Unity.Entitas/                  # Unity 客户端的实体系统（可选的 UPM 包 com.fantasy.next.unity.entitas）
├── Tools/
│   ├── ProtocolExport/                     # 协议导出工具 + NetworkProtocol（.proto、RoamingType.conf）
│   └── ProtocolEditor/                     # 协议可视化编辑器（Avalonia）
├── Plugins/
│   └── fantasy/                            # 官方 AI Skills
├── Demo/
│   ├── DotNet/                             # 服务器 + 控制台客户端，覆盖主要功能
│   ├── Http/                               # 只有 HTTP 服务的服务器
│   └── Unity/                              # 服务器 + Unity 客户端工程
└── Docs/                                   # 使用文档
```

---

## 🚀 安装

> 🤖 用 AI 开发的话，先装好 [AI Skills](#第一步安装-ai-skills只需一次)，再对 AI 说一句“用 Fantasy 帮我搭一个游戏服务器”就行，下面的步骤 AI 会替你完成。

```bash
dotnet add package Fantasy-Next.Server   # 服务器（net10.0 / net11.0）
dotnet add package Fantasy-Next.DotNet   # .NET 客户端（net10.0 / net11.0）
```

服务器入口只有两行：

```csharp
using Fantasy.Generated;

await new MyGame_Server_AssemblyInitializer().Initialize(); // 类名 = 程序集名（. 和 - 换成 _）+ _AssemblyInitializer
Fantasy.Host.Run(args);
```

首次构建会在项目目录生成 `Fantasy.jsonc`，`dotnet run` 即可启动，默认配置的解读见 [启动服务器](Docs/01-Startup/01-Server.md)。

| 方式 | 文档 |
|------|------|
| 包一览、NuGet、Unity（OpenUPM） | [通过包管理器安装](Docs/00-Installation/01-Package.md) |
| 源码引用（调试或修改框架） | [通过源码安装](Docs/00-Installation/02-Source.md) |

两篇文末都附有一段提示词，交给 AI 编程助手即可自动完成安装、配置与升级。

想先看效果：`cd Demo/DotNet/Server && dotnet run`，再在另一个终端 `cd Demo/DotNet/Client && dotnet run`。

---

## 🧪 示例项目

| 示例 | 内容 | 入口 |
|------|------|------|
| **Demo/DotNet** | 请求响应、单向消息与全部字段类型、服务器推送、Gate → Map 内网通信、漫游、传送与传送中发消息、Scene 生命周期；客户端自动核对结果，可作冒烟测试 | [README](Demo/DotNet/README.md) |
| **Demo/Http** | 只有 Web Scene 的服务器：GET / POST 接口、参数校验、Scene 定时器等待、`HttpLifecycle` 配置 CORS | [README](Demo/Http/README.md) |
| **Demo/Unity** | 服务器 + Unity 客户端工程，演示 `com.fantasy.next.unity` 的接入方式 | [Demo/Unity](Demo/Unity/) |

---

## 📚 文档导航

| 部分 | 文档 |
|------|------|
| 🤖 **AI 开发** | [AI Skills 安装与说明](Plugins/fantasy/README.md) |
| 🚀 **安装** | [通过包管理器安装](Docs/00-Installation/01-Package.md) · [通过源码安装](Docs/00-Installation/02-Source.md) |
| ▶️ **启动** | [服务器](Docs/01-Startup/01-Server.md) · [.NET 客户端](Docs/01-Startup/02-DotNetClient.md) · [Unity 客户端](Docs/01-Startup/03-Unity.md) |
| 🖥️ **服务器** | [配置](Docs/02-Server/01-Configuration.md) · [命令行与部署](Docs/02-Server/02-CommandLine.md) · [Scene 与生命周期](Docs/02-Server/03-SceneAndLifecycle.md) · [日志](Docs/02-Server/04-Logging.md) · [数据库](Docs/02-Server/05-Database.md) |
| 🌐 **网络通信** | [协议](Docs/03-Networking/01-Protocol.md) · [导出工具](Docs/03-Networking/02-ProtocolExport.md) · [Session](Docs/03-Networking/03-Session.md) · [消息处理器](Docs/03-Networking/04-MessageHandler.md) · [服务器间通信](Docs/03-Networking/05-InnerMessaging.md) · [漫游与传送](Docs/03-Networking/06-Roaming.md) · [HTTP](Docs/03-Networking/07-Http.md) · [客户端接收推送](Docs/03-Networking/08-ClientMessage.md) |
| 🧩 **核心系统** | [Entity](Docs/04-CoreSystems/01-Entity.md) · [事件系统](Docs/04-CoreSystems/02-Event.md) · [EventAwaiter](Docs/04-CoreSystems/03-EventAwaiter.md) · [定时器](Docs/04-CoreSystems/04-Timer.md) · [FTask](Docs/04-CoreSystems/05-FTask.md) · [协程锁](Docs/04-CoreSystems/06-CoroutineLock.md) · [对象池](Docs/04-CoreSystems/07-ObjectPool.md) · [Unity 实体系统](Docs/04-CoreSystems/08-UnityEntity.md) |
| 🚧 **进阶** | [服务发现](Docs/05-Advanced/01-SceneDiscovery.md) · [程序集](Docs/05-Advanced/02-Assembly.md) · [源码生成器](Docs/05-Advanced/03-SourceGenerator.md) · [热重载](Docs/05-Advanced/04-HotReload.md) |

完整目录与学习路径：**[📖 Docs/README.md](Docs/README.md)**

---

## 💬 社区与支持

- **QQ 讨论群**：**569888673**
- **联系邮箱**：362946@qq.com
- **GitHub Issues**：[提交问题](https://github.com/qq362946/Fantasy/issues)
- **B站视频教程**：[空间主页](https://space.bilibili.com/382126312)

---

## 🙏 致谢

感谢所有为 Fantasy 做出贡献的开发者！

[![Contributors](https://contrib.rocks/image?repo=qq362946/Fantasy)](https://github.com/qq362946/Fantasy/graphs/contributors)

Fantasy-Next 使用或参考了以下优秀的开源项目：[MemoryPack](https://github.com/Cysharp/MemoryPack)、[LightProto](https://github.com/dameng324/LightProto)、[MongoDB C# Driver](https://github.com/mongodb/mongo-csharp-driver)、[System.CommandLine](https://github.com/dotnet/command-line-api)、[Avalonia](https://github.com/AvaloniaUI/Avalonia)。

---

<div align="center">

### 🎉 如果 Fantasy-Next 对你有帮助，请给个 Star ⭐

**Built with ❤️ by Fantasy Team | Made for Game Developers & AI**

[⬆ 回到顶部](#fantasy-next)

</div>
