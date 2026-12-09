<!-- 由 Docs/01-Startup/02-DotNetClient.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 启动 .NET 客户端

.NET 客户端（`Fantasy-Next.DotNet`）用于机器人、压测、各类工具和桌面程序。本文分别用控制台和 WPF 写一个最小的客户端，连上 [启动服务器](startup-server.md) 里跑起来的 Gate。

启动方式取决于程序有没有自己的 UI 线程：

| 环境 | 启动 | 关闭 |
|------|------|------|
| 控制台（机器人、压测、工具），没有同步上下文 | `Client.Run(委托)` | 委托返回后自动关闭 |
| WPF、WinForms 等，有自己的 UI 线程 | `Client.Start()` | `Client.CloseAsync()` |

两种方式都必须先调用本程序集的 `Initialize()`，再调用 `Session.Connect`。初始化类的命名规则和多个程序集的写法与服务器相同，见 [启动服务器 · 初始化类的名字](startup-server.md#初始化类的名字)。

> **注意**：一个进程只能启动一次客户端，重复调用 `Client.Run` / `Client.Start` 会抛 `InvalidOperationException`。需要多条连接（例如压测）时，多次调用 `Session.Connect` 即可。

## 1. 控制台程序

`Program.cs`：

```csharp
using Fantasy;
using Fantasy.Generated;
using Fantasy.Network;

// 控制台没有同步上下文，await 之后会跑到任意线程池线程上。
// Client.Run 在当前线程安装并驱动一个同步上下文，每次 await 之后都回到这个线程，写法和单线程程序一样。
// 委托执行完（或抛出异常）后，关闭所有 Session 再返回，程序随之结束。
Fantasy.Client.Run(async () =>
{
    // 类名按程序集名生成，这里假设程序集名是 MyGame.Client。
    await new MyGame_Client_AssemblyInitializer().Initialize();

    // 地址和协议要与服务器 Gate 的 outer 一致，默认配置是 TCP 20000。
    // 服务器换成 KCP 或 WebSocket 时，这里也要跟着换。
    var session = await Session.Connect("127.0.0.1:20000", NetworkProtocolType.TCP);
    session.Disconnected += (s, reason) => Console.WriteLine($"已断开：{reason}");
    Console.WriteLine("已连接服务器");

    // 委托返回后客户端就会关闭；常驻的机器人在这里继续 await 你的业务逻辑。
});
```

## 2. WPF / WinForms

这类程序已经有 UI 线程和它的同步上下文，**不要用 `Client.Run`**，它会占住当前线程。改为启动时调用 `Client.Start()`，退出时调用 `Client.CloseAsync()`。以 WPF 的 `App.xaml.cs` 为例：

```csharp
using System.Windows;
using Fantasy;
using Fantasy.Generated;
using Fantasy.Network;

public partial class App : Application
{
    private Session _session;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 只启动框架自己的后台线程，UI 线程照常由 WPF 驱动。
        Fantasy.Client.Start();
        await new MyGame_Client_AssemblyInitializer().Initialize();

        // 在 UI 线程上调用 Connect：await 之后的代码和 Disconnected 回调都回到 UI 线程，可以直接操作控件。
        _session = await Session.Connect("127.0.0.1:20000", NetworkProtocolType.TCP);
        _session.Disconnected += (s, reason) => MessageBox.Show($"已断开：{reason}");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // 关闭所有 Session 和框架线程。CloseAsync 不依赖 UI 线程，这里同步等它完成，避免进程先退出。
        Fantasy.Client.CloseAsync().GetAwaiter().GetResult();
        base.OnExit(e);
    }
}
```

WinForms 写法相同：在主窗体的 `Load` 事件里启动和连接，在 `FormClosed` 事件里关闭。

> **注意**：服务器主动推送的消息，`Message<T>` 处理器和 `session.On<T>` 的回调都在框架线程上执行，不在 UI 线程。要在里面更新界面，WPF 用 `Dispatcher.Invoke`，WinForms 用 `Control.Invoke`。

## 3. 运行

1. 先启动服务器，确认日志里出现 `Startup Complete`。
2. 再运行客户端项目（IDE 里直接运行，或 `dotnet run`）。

控制台程序输出 `已连接服务器` 即连接成功。服务器没启动或地址不对时，`Session.Connect` 会在超时（默认 5 秒）后抛出异常。

连接参数（超时、心跳）、断开原因和发送消息的方式，见 [Session 与客户端通信](session.md)。

## 下一步

- [网络协议定义](protocol.md) / [协议导出工具](protocol-export.md)：定义要收发的消息，导出客户端代码。
- [客户端接收服务器推送](client-message.md)：`Message<T>` 处理器和 `session.On<T>` 监听。
- 完整可运行的例子见 `Demo/DotNet`。
