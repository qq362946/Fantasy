<!-- 由 Docs/02-Server/02-CommandLine.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 命令行参数与部署

`Host.Run(args)` 按命令行参数决定读哪份配置、启动配置里的哪些进程。入口代码和默认配置见 [启动服务器](startup-server.md)。本文说明所有参数、开发和生产环境怎么启动，以及怎么让服务器正常关闭。

## 1. 参数一览

| 参数 | 简写 | 默认值 | 说明 |
|------|------|--------|------|
| `--runtimeMode` | `-m` | `Develop` | `Develop` 启动配置里的所有进程；`Release` 只启动 `--pid` 指定的那一个。**区分大小写** |
| `--pid` | `-p` | `0` | 配置里进程的 `id`，只能写一个。`Release` 模式必填 |
| `--startupGroup` | `-g` | `0` | 不为 0 时，启动配置里 `startupGroup` 等于这个值的所有进程，**此时忽略 `-m` 和 `-p`** |
| `--config` | `-c` | 输出目录下的 `Fantasy.jsonc` | 配置文件路径。相对路径**相对于输出目录**，不是当前工作目录 |
| `--discovery` | `-d` | 空 | 服务发现名字，覆盖配置里的 `discovery.provider`，见 [服务发现](scene-discovery.md) |
| `--processType` | `-a` | `Game` | 保留参数，只显示在启动日志里，不影响启动 |

```bash
dotnet MyGame.Server.dll --help                                  # 查看所有参数
dotnet MyGame.Server.dll -m Release -p 1 -c /etc/mygame/Fantasy.jsonc   # 长短写法等价，值和参数之间用空格分隔
```

`--help` 或参数写错时，`Host.Run` 只打印帮助或错误信息就返回，不启动，也不抛异常。

## 2. 启动哪些进程

以这份配置为例（只列出进程部分）：

```jsonc
"processes": [
  { "id": 1, "startupGroup": 1, "scenes": [ /* Gate */ ] },
  { "id": 2, "startupGroup": 1, "scenes": [ /* Map  */ ] },
  { "id": 3, "startupGroup": 2, "scenes": [ /* Chat */ ] }
]
```

| 命令 | 启动的进程 |
|------|------------|
| `dotnet MyGame.Server.dll` | 1、2、3（默认 `Develop`，都在当前这一个系统进程里） |
| `dotnet MyGame.Server.dll -m Release -p 2` | 2 |
| `dotnet MyGame.Server.dll -g 1` | 1、2 |
| `dotnet MyGame.Server.dll -m Release` | 无，`--pid` 为 0，抛 `NotFoundProcessConfigException` |
| `dotnet MyGame.Server.dll -g 9` | 无，抛 `InvalidOperationException: No Process was started.` |
| `dotnet MyGame.Server.dll -m release -p 1` | 无，模式名区分大小写，抛 `NotSupportedException` |

同一份配置，开发时一个进程跑全部，上线后拆成多个系统进程，代码不用改。同一系统进程里的 Scene 之间走本地通道，跨进程的走内网，见 [服务器间通信](inner-messaging.md)。

## 3. 开发环境

日常用默认的 `Develop` 最方便，所有 Scene 在一个进程里，断点可以跨 Scene 调试。需要验证跨进程通信时，再分别启动多个 `Release` 进程。

`dotnet run` 传参数要写在 `--` 后面：

```bash
dotnet run -- -m Release -p 1
```

在 IDE 里切换启动方式，可以在入口项目的 `Properties/launchSettings.json` 里为每种方式建一个配置，Rider 和 Visual Studio 的运行按钮旁边就能选：

```json
{
  "profiles": {
    "全部进程": { "commandName": "Project", "commandLineArgs": "-m Develop" },
    "进程 1":   { "commandName": "Project", "commandLineArgs": "-m Release -p 1" },
    "启动组 1": { "commandName": "Project", "commandLineArgs": "-g 1" }
  }
}
```

## 4. 生产环境

```bash
dotnet publish MyGame.Server -c Release -o ./publish   # 通过 NuGet 安装时，Fantasy.jsonc 会一起复制到发布目录
cd publish

# 每个进程一个系统进程
dotnet MyGame.Server.dll -m Release -p 1 -c /etc/mygame/Fantasy.jsonc

# 或者按启动组，一台机器一条命令
dotnet MyGame.Server.dll -g 1 -c /etc/mygame/Fantasy.jsonc
```

- **显式传参**：生产环境写全 `-m Release -p N -c <绝对路径>`，不要依赖默认值。
- **敏感信息**：连接串写成 `${环境变量}`，见 [配置详解 · 环境变量](configuration.md#环境变量)。
- **容器里的监听地址**：`outerBindIP`、`innerBindIP` 一般要写 `0.0.0.0`。这时如果开了服务发现，必须配置 `discovery.advertiseIP`。

## 5. 关闭服务器

不管是按 Ctrl+C、在代码里取消，还是启动失败、运行时出错，`Host.Run` 返回前都会按顺序关闭：

1. 从服务发现注销本地 Scene（开了服务发现时）；
2. 释放每个 Scene，**最先执行 `SceneLifecycle.OnDestroy`**，这时网络、计时器、数据库都还能用，适合在这里保存数据；
3. 停止 Scene 线程，`Host.Run` 返回。

关闭时如果 `OnDestroy` 里有耗时的保存操作，退出也会相应变慢，这是正常的。

### 在代码里关闭

用带 `CancellationTokenSource` 的重载，在任意线程调用 `Cancel()` 即可，比如 GM 命令或运维接口：

```csharp
using Fantasy.Generated;

await new MyGame_Server_AssemblyInitializer().Initialize();

// 把它存到你的业务代码能访问到的地方，需要关服时调用 Cancel()。按 Ctrl+C 同样会取消它。
using var shutdown = new CancellationTokenSource();
Fantasy.Host.Run(args, shutdown);
```

### 处理 SIGTERM（docker / systemd / kill）

`Host.Run` 只处理 Ctrl+C（SIGINT）。`docker stop`、`systemctl stop`、`kill` 发的是 SIGTERM，不处理的话进程会直接退出，**`OnDestroy` 不会执行**。把 SIGTERM 转成取消：

```csharp
using System.Runtime.InteropServices;
using Fantasy.Generated;

await new MyGame_Server_AssemblyInitializer().Initialize();

using var shutdown = new CancellationTokenSource();

// 拦截 SIGTERM：阻止运行时立刻退出，改为取消令牌，让 Host 走完整的关闭流程。
using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
{
    context.Cancel = true;
    shutdown.Cancel();
});

Fantasy.Host.Run(args, shutdown);
```

容器或服务管理器的停止超时（例如 `docker stop` 的 `--time`）要大于 `OnDestroy` 保存数据的耗时。

### 退出码

`Host.Run` 没有返回值：正常关闭时正常返回，启动失败或运行时出错时关闭完再抛出异常。运维脚本需要用退出码判断时，自己包一层：

```csharp
try
{
    Fantasy.Host.Run(args, shutdown);
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine($"服务器异常退出：{e}");
    return 1;
}
```

## 6. 在代码里读取启动参数

解析后的参数在 `Host.CommandLineOptions` 里，只读，`Host.Run` 解析完之后才有值：

```csharp
var options = Fantasy.Host.CommandLineOptions;
// RuntimeMode、ProcessId、StartupGroup、ConfigPath、Discovery、ProcessType 分别对应上表的参数。
var isDevelop = options.RuntimeMode == "Develop";
```

## 7. 常见启动失败

| 异常 | 原因 |
|------|------|
| `NotSupportedException`：不支持的 RuntimeMode 类型 | `-m` 不是 `Develop` 或 `Release`（区分大小写） |
| `NotFoundProcessConfigException` | `Release` 模式没写 `-p`，或者这个 id 在配置里不存在 |
| `InvalidOperationException`：No Process was started. | `-g` 指定的启动组在配置里没有进程 |
| `NotSupportedException`：Scene discovery '...' is not registered | 配置或 `-d` 指定的服务发现没有用 `Host.AddSceneDiscovery` 注册 |
| `FileNotFoundException` 等 IO 异常 | `-c` 路径不对，注意相对路径是相对于输出目录的 |
| `JsonException` | 配置格式错误或没有通过校验，见 [配置详解 · 启动报错](configuration.md#5-启动报错) |
| `OnCreate` 里抛出的异常 | 某个 Scene 初始化失败，整个启动中止，这个 Scene 的 `OnDestroy` 不会执行 |

## 相关文档

- [Fantasy.jsonc 配置详解](configuration.md)
- [Scene 与生命周期](scene-lifecycle.md)：`OnCreate`、`OnDestroy` 的执行时机
- [日志系统](logging.md)：给 `Host.Run` 传自定义日志
- [服务发现](scene-discovery.md)
