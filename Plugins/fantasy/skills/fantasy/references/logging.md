<!-- 由 Docs/02-Server/04-Logging.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 日志系统

业务代码和框架内部都调用静态类 `Log`，`Log` 把每条日志转给当前的 `ILog` 实现。默认实现是 `ConsoleLog`：按级别着色写到控制台，没有时间戳，不写文件，适合开发。生产环境要写文件、接 Serilog / NLog 或日志平台时，自己实现一个 `ILog` 传给 `Host.Run`。

所有类型都在命名空间 `Fantasy` 下。

## 1. 写日志

```csharp
using Fantasy;

Log.Debug("调试信息");
Log.Info($"玩家登录 accountId={accountId}");
Log.Warning("账号没有名字");
Log.Info("accountId={0}", accountId);  // 先 string.Format 再输出，占位符是 {0}，不是结构化日志的 {Name}；和插值写法结果一样

Log.Error(e);                          // 记录异常：输出 e.ToString()，带异常自己的堆栈
Log.Error("订单状态不对");              // 在消息后追加当前调用栈，有开销，不要用在高频路径上
Log.Trace("跟踪");                      // 同样追加调用栈；TraceInfo 和它一样

// 不要写 Log.Error(e.Message)：会丢掉异常的堆栈，只剩调用 Log.Error 这里的栈。
// 想让异常额外带上一段堆栈，写进 e.Data["StackTrace"]，Log.Error(e) 会把它输出在异常前面。
e.Data["StackTrace"] = new System.Diagnostics.StackTrace(1, true).ToString();
```

- **没有最低级别开关**，`Debug` 在生产环境也会输出。要按级别过滤，在自己的 `ILog` 里做，或者交给日志库的最低级别配置。
- **`Host.Run` 之前不能用 `Log`**：`Log` 在 `Host.Run` 解析完命令行之后才初始化，之前调用会抛 `NullReferenceException`，这时用 `Console.WriteLine`。传了 `--help` 或参数写错时，`Host.Run` 不初始化日志就返回，之后也不能用。
- `ConsoleLog` 先设置颜色再输出，多个 Scene 线程同时写日志时颜色偶尔会错位，内容不受影响。

## 2. 接入自定义日志

实现 `ILog`，传给 `Host.Run` 的 `log` 参数，这是唯一的注册入口。下面以 Serilog 为例（需要自己安装 `Serilog`、`Serilog.Sinks.Console`、`Serilog.Sinks.File`），NLog 等其他库写法相同：

```csharp
using Fantasy;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace MyGame.Server;

// 每个 Scene 在自己的线程上写日志，实现必须线程安全（Serilog、NLog 本身是）。
// 日志调用发生在 Scene 线程上，不要同步写网络或慢磁盘，否则会拖慢这个 Scene；写远端要用异步或缓冲的输出目标。
// 实现内部不要再调用 Fantasy.Log，会递归。
public sealed class SerilogLog : ILog, IDisposable
{
    private Logger _logger;

    // Host.Run 初始化日志时调用一次，参数是命令行的 --pid 和 --runtimeMode。
    // 这时 Fantasy.jsonc 还没加载，不能读 Config.*，日志路径之类只能用这两个参数、环境变量或日志库自己的配置文件。
    // Develop 模式下所有进程在同一个系统进程里，只有这一个 ILog，processId 是 --pid 的值（默认 0），区分不了进程。
    public void Initialize(string processId, string processMode)
    {
        _logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.Console(outputTemplate: "{Timestamp:HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}")
            .WriteTo.File($"logs/server-{processId}-.log", rollingInterval: RollingInterval.Day)
            .CreateLogger();
    }

    // 框架只调用这 5 个单参数方法，传进来的是已经拼好的文本（Error、Trace 已带上调用栈）。
    // 用 {Text:l} 原样输出，避免消息里的 { } 被 Serilog 当成模板解析。
    private void Write(LogEventLevel level, string message) => _logger.Write(level, "{Text:l}", message);

    public void Trace(string message)   => Write(LogEventLevel.Verbose, message);
    public void Debug(string message)   => Write(LogEventLevel.Debug, message);
    public void Info(string message)    => Write(LogEventLevel.Information, message);
    public void Warning(string message) => Write(LogEventLevel.Warning, message);
    public void Error(string message)   => Write(LogEventLevel.Error, message);

    // 接口里还有带 sceneName、带 params 的 15 个重载，框架目前都不调用，但必须实现，统一转给上面的方法。
    public void Trace(string sceneName, string message)   => Trace($"[{sceneName}] {message}");
    public void Debug(string sceneName, string message)   => Debug($"[{sceneName}] {message}");
    public void Info(string sceneName, string message)    => Info($"[{sceneName}] {message}");
    public void Warning(string sceneName, string message) => Warning($"[{sceneName}] {message}");
    public void Error(string sceneName, string message)   => Error($"[{sceneName}] {message}");

    public void Trace(string message, params object[] args)   => Trace(string.Format(message, args));
    public void Debug(string message, params object[] args)   => Debug(string.Format(message, args));
    public void Info(string message, params object[] args)    => Info(string.Format(message, args));
    public void Warning(string message, params object[] args) => Warning(string.Format(message, args));
    public void Error(string message, params object[] args)   => Error(string.Format(message, args));

    public void Trace(string sceneName, string message, params object[] args)   => Trace(sceneName, string.Format(message, args));
    public void Debug(string sceneName, string message, params object[] args)   => Debug(sceneName, string.Format(message, args));
    public void Info(string sceneName, string message, params object[] args)    => Info(sceneName, string.Format(message, args));
    public void Warning(string sceneName, string message, params object[] args) => Warning(sceneName, string.Format(message, args));
    public void Error(string sceneName, string message, params object[] args)   => Error(sceneName, string.Format(message, args));

    public void Dispose() => _logger?.Dispose(); // 刷新缓冲、关闭文件
}
```

`Program.cs`：

```csharp
using Fantasy.Generated;

await new MyGame_Server_AssemblyInitializer().Initialize();

// 不要在 Host.Run 之前自己调用 Log.Initialize 来注册，Host.Run 会用 log 参数重新初始化，把它覆盖掉。
using var log = new SerilogLog();
Fantasy.Host.Run(args, log);
// Host.Run 返回时服务器已经关闭，using 结束时 Dispose 刷新日志。
```

接上之后，`ILog.Info` 收到的第一条日志就是启动摘要（`Fantasy Next 1.0.5 ...` 那几行），看到它就说明生效了。

> **注意**：Serilog 命名空间里也有一个静态类 `Log`。同一个文件里同时 `using Fantasy;` 和 `using Serilog;` 时，`Log.Info(...)` 会有歧义，业务代码里写 `Fantasy.Log.Info(...)`，或者别同时引入这两个命名空间。

## 3. HTTP 服务的日志

Scene 开了 [HTTP 服务](http.md) 时，框架会清掉 ASP.NET Core 自带的日志提供者，只把它的 **Warning 及以上**转进 `Log`，所以只需要接一处日志输出：

```text
Warning            → Log.Warning("[HTTP] {消息}")
Error / Critical   → Log.Error("[HTTP] {消息}")，后面还会被追加一段调用栈
有异常时            消息后面追加 \n{exception}
Information 及以下  丢弃
```

控制器里没捕获的异常、Kestrel 的错误都会带着 `[HTTP]` 前缀出现在你的 `ILog` 里。这个转发固定只收 Warning 及以上，调低 `builder.Logging` 的级别也不会让 Info 经过它。确实需要 ASP.NET Core 的请求日志时，在这个 Scene 的 `HttpLifecycle` 里另加一个提供者，这条输出不经过 `Log`：

```csharp
[Collectible("Web")] // 每种 Scene 只能有一个 HttpLifecycle，已经有了就合并进去
public sealed class WebHttpLifecycle : HttpLifecycle
{
    protected override async FTask OnConfigureServices(Scene scene, WebApplicationBuilder builder, IMvcBuilder mvcBuilder)
    {
        builder.Logging.SetMinimumLevel(LogLevel.Information);
        builder.Logging.AddConsole(); // ASP.NET Core 自带的控制台日志
        await FTask.CompletedTask;
    }
}
```

## 4. 客户端的日志

.NET 客户端和 Unity 客户端各有一套 `Log` / `ILog`，用法和服务器一样，接口不通用：

| | 服务器 | .NET 客户端 | Unity 客户端 |
|------|------|------|------|
| `ILog.Initialize` | `(string processId, string processMode)` | `()` | `()` |
| 默认实现 | `ConsoleLog` | `ConsoleLog` | `UnityLog`，输出到 Unity Console |
| 注册入口 | `Host.Run(args, log)` | `Client.Run(..., log)` / `Client.Start(log)` | `Client.Start(log)` |

客户端启动方式见 [启动 .NET 客户端](startup-dotnet-client.md)、[启动 Unity 客户端](startup-unity.md)。

## 相关文档

- [命令行参数与部署](command-line.md)：`Host.Run` 的重载和关闭流程
- [HTTP 服务](http.md)
