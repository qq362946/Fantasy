<!-- 由 Docs/01-Startup/01-Server.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 启动服务器

服务器启动只需要两样东西：入口代码和 `Fantasy.jsonc` 配置文件。本文先用默认配置把服务器跑起来，再解释配置为什么这样写。还没安装的，先看 [通过包管理器安装](install-package.md)。

## 1. 入口代码

`Program.cs`：

```csharp
using Fantasy.Generated; // 生成的初始化类都在这个命名空间

// 初始化类由源码生成器按程序集名生成，这里假设程序集名是 MyGame.Server，要换成你自己的。
// 它把本程序集的协议、消息处理器、实体系统注册给框架，所以必须在 Host.Run 之前调用。
await new MyGame_Server_AssemblyInitializer().Initialize();

// 解析命令行参数 → 读取 Fantasy.jsonc → 按配置启动进程和 Scene（框架自身的程序集在这里初始化）。
// 之后一直运行，按 Ctrl+C 正常关闭并返回。
Fantasy.Host.Run(args);
```

### 初始化类的名字

生成器给每个引用了框架的程序集都生成一个初始化类，类名的规则是：**程序集名里的 `-` 和 `.` 换成 `_`，再加上 `_AssemblyInitializer`**。程序集名默认就是 csproj 的文件名，如果 csproj 里设置了 `<AssemblyName>`，以设置的为准。

| 程序集名 | 初始化类 |
|----------|----------|
| `Server` | `Server_AssemblyInitializer` |
| `MyGame.Server` | `MyGame_Server_AssemblyInitializer` |
| `My-Game.Hotfix` | `My_Game_Hotfix_AssemblyInitializer` |

不确定名字的话，在 IDE 里输入 `new` 再敲程序集名的开头几个字母，补全列表里就能看到。

### 多个程序集

业务拆成多个程序集时（例如 Entity、Hotfix 分成两个类库），**每个程序集都要调用一次自己的 `Initialize()`**。漏掉的程序集不会报错，但它里面的协议和消息处理器都不会注册，收到消息也没有处理器响应。

```csharp
using Fantasy.Generated;

// 入口项目要引用这些类库，才能访问到它们的初始化类。
await new MyGame_Entity_AssemblyInitializer().Initialize();
await new MyGame_Hotfix_AssemblyInitializer().Initialize();
await new MyGame_Server_AssemblyInitializer().Initialize(); // 入口程序集自己的也不要漏

Fantasy.Host.Run(args);
```

## 2. 默认配置

通过 NuGet 安装后，首次构建会在项目目录生成 `Fantasy.jsonc`（源码安装时从仓库的 `Packages/Server/Config/Fantasy.jsonc` 复制）。下面是这份配置，注释比生成的文件多了几条，解释为什么这样配：

```jsonc
{
  // 编辑器按这个文件提供补全和检查，不影响运行。
  "$schema": "./Fantasy.schema.json",

  // 游戏世界（区服）和它用到的数据库。
  "worlds": [
    {
      "id": 1,
      "name": "WorldA",
      "databases": [
        // 只声明、没写 "connection"，启动时不会连接，没装 MongoDB 也能跑。
        // 带密码的连接串写成 "${环境变量名}"，从环境变量里取。
        { "name": "fantasy_next", "type": "MongoDB" }
      ]
    }
  ],

  // 部署按 机器 → 进程 → Scene 三层嵌套。
  // 本地开发用一台机器、一个进程，所有 Scene 在同一个进程里，直接运行就能调试全部逻辑。
  "machines": [
    {
      "id": 1,
      // IP 都写 127.0.0.1，只在本机访问。
      "outerIP": "127.0.0.1",
      "outerBindIP": "127.0.0.1",
      "innerBindIP": "127.0.0.1",
      "processes": [
        {
          "id": 1,
          // Scene 是业务的基本单位，每个 Scene 运行在自己的线程上。
          // type 是你自己定的名字，消息处理器按 type 注册到对应的 Scene。
          // innerPort 用于服务器之间通信，客户端连不到。
          // Scene 的 id 会编进实体的 Id 里，上线后不要改。
          "scenes": [
            // Gate 是客户端唯一的入口，所以只有它写了 outer，对外监听 TCP 20000。
            { "id": 1, "world": 1, "type": "Gate", "innerPort": 10001, "outer": { "protocol": "TCP", "port": 20000 } },
            { "id": 2, "world": 1, "type": "Map", "innerPort": 10002 },
            { "id": 3, "world": 1, "type": "Chat", "innerPort": 10003 },
            // 第二个 Map：演示在两个 Map 之间传送，不需要可以删掉。
            { "id": 4, "world": 1, "type": "Map", "innerPort": 10004 }
          ]
        }
      ]
    }
  ]

  // 运行参数都有默认值，需要调整时再加，比如：
  //   "network": { "maxMessageSize": 1048560 },
  //   "session": { "idleTimeout": 8000, "idleInterval": 5000 },
  //   "roaming": { "migrateTimeout": 10000, "maxPendingPackets": 256 }
}
```

每个字段的含义、多机多进程的写法、网络和 Session 等运行参数，见 [Fantasy.jsonc 配置详解](configuration.md)。

## 3. 启动

在 IDE 里直接运行服务器项目（Rider 点击 **Run**，Visual Studio 按 **F5**），或在项目目录执行：

```bash
dotnet run
```

启动成功后，日志里会看到类似下面的输出（数值因环境而异）：

```text
Fantasy Next 1.0.0
  Runtime   .NET 10.0.0 | osx-arm64 | JIT | Workstation GC
  Startup   Develop | all processes | type Game | group 0
  Topology  1 machine | 1 world | 1 process | 4 scenes
  Discovery config only
  Limits    message 1 MB | session idle 8 s, checked every 5 s
Process:1 Startup Complete SceneCount:4
```

- `Startup` 一行的 `Develop` 是默认运行模式：启动配置里的**所有**进程，全部运行在当前这一个系统进程里，适合本地开发。
- `Topology` 一行是本次加载的配置规模，和上面的配置对得上就说明配置读取正确。
- 看到 `Startup Complete`，Gate 已经在 `127.0.0.1:20000` 等待客户端连接。按 `Ctrl+C` 关闭服务器。

> **注意**：程序运行时读取的是**输出目录**里的 `Fantasy.jsonc`，不是项目目录里的。修改配置后要重新构建（`dotnet run` 会自动构建），直接运行 `bin/` 下的程序前先 `dotnet build`。

## 4. 部署时的启动方式

生产环境通常每个进程单独运行，用 `Release` 模式加 `--pid` 指定要启动配置里的哪个进程：

```bash
# -m Release：只启动 -p 指定的那个进程（这里是配置里 id 为 1 的进程）
dotnet MyGame.Server.dll -m Release -p 1
```

用 `-c` 可以指定其他位置的配置文件。所有命令行参数、部署和关闭方式，见 [命令行参数与部署](command-line.md)。

## 下一步

- [启动 .NET 客户端](startup-dotnet-client.md) / [启动 Unity 客户端](startup-unity.md)：连接这个服务器。
- [Scene 与生命周期](scene-lifecycle.md)：理解 Scene 的线程模型和创建、销毁时机。
- [网络协议定义](protocol.md) / [协议导出工具](protocol-export.md)：定义客户端和服务器之间的消息。
