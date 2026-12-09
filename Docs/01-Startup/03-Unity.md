# 启动 Unity 客户端

本文说明在 Unity 里怎么启动客户端，并连上 [启动服务器](01-Server.md) 里跑起来的 Gate。开始前，确认已经按 [通过包管理器安装 · Unity 客户端](../00-Installation/01-Package.md#unity-客户端) 装好包并注册了程序集。

## 1. 启动代码

启动客户端只需要两步：`Client.Start()` 和 `Session.Connect`。放在你项目启动流程里合适的地方调用即可，比如游戏入口脚本、登录流程，只要在主线程上就行。两步也可以分开，例如游戏启动时调用 `Client.Start()`，到点击登录时再 `Session.Connect`。下面以某个 MonoBehaviour 的 `Start` 为例：

```csharp
using Fantasy;
using Fantasy.Network;
using UnityEngine;

public sealed class GameEntry : MonoBehaviour // 换成你自己的入口脚本
{
    private async void Start()
    {
        // 和 .NET 客户端不同：不需要手动调用 Initialize()。
        // 在 Fantasy 菜单 → 程序集注册 里登记过的程序集，会由 Client.Start() 自动初始化。
        // 它会创建一个 DontDestroyOnLoad 的 [Fantasy] 对象，在它的 Update 里驱动网络回调和计时器，切换场景不受影响。
        // 运行期间只能调用一次，重复调用会抛 InvalidOperationException，所以要放在只会执行一次的地方。
        Client.Start();

        // Connect 会先等程序集初始化完成；初始化抛出的异常也会在这里抛出。
        // 地址和协议与服务器 Gate 的 outer 一致（默认 TCP 20000）。
        // 发布 WebGL 时只能用 WebSocket，服务器 Gate 的 outer.protocol 也要改成 WebSocket。
        // 连接失败（服务器没启动、地址不对）会在超时（默认 5 秒）后抛出异常，Console 里能看到。
        var session = await Session.Connect("127.0.0.1:20000", NetworkProtocolType.TCP);

        // await 之后的代码、Disconnected 回调、消息处理器、计时器都在 Unity 主线程执行，可以直接操作 GameObject。
        session.Disconnected += (s, reason) => Debug.Log($"已断开：{reason}");
        Debug.Log($"已连接服务器 {session.RemoteAddress}");
    }
}
```

> **注意**：Fantasy 的 API 和 Unity API 一样，只能在主线程调用。在 `Task.Run` 等其他线程里调用 `Session.Connect`、发消息，编辑器和 Development Build 里会直接抛 `InvalidOperationException`，正式包里不检查，但同样不安全（Session 和 Socket 发送都没有加锁）。

关闭不需要手动处理：退出播放模式、退出程序，或者 `[Fantasy]` 对象被销毁时，客户端会自动关闭所有 Session。需要提前关闭（例如回到登录界面重新连接）时调用 `Client.Close()`，关闭后可以再次调用 `Client.Start()`。

## 2. 运行

先启动服务器，再在 Unity 里点击 **Play**，让上面的代码执行。

**Console** 里出现 `已连接服务器 127.0.0.1:20000` 即连接成功。播放时在 **Hierarchy** 中选中 `[Fantasy]` 对象，**Inspector** 的“已注册程序集”里能看到你的程序集。

> **注意**：如果连接成功但收不到消息，多半是程序集没有注册成功。打开 **Fantasy → 程序集注册**，确认你的程序集卡片是绿色的；黄色表示还在等编译生成注册代码。已登记的程序集找不到时（改名、删除、打包被裁剪），`Client.Start()` 会在 Console 里报错，提示去这个窗口检查。

连接参数、断开处理和发送消息的方式，见 [Session 与客户端通信](../03-Networking/03-Session.md)。

## 下一步

- [网络协议定义](../03-Networking/01-Protocol.md) / [协议导出工具](../03-Networking/02-ProtocolExport.md)：定义要收发的消息，导出客户端代码到已注册的程序集。
- [客户端接收服务器推送](../03-Networking/08-ClientMessage.md)：`Message<T>` 处理器和 `session.On<T>` 监听。
- [Unity 客户端的实体系统](../04-CoreSystems/08-UnityEntity.md)：可选，用实体、组件、系统组织客户端逻辑，和网络互相独立。
- 完整工程见 [`Demo/Unity`](../../Demo/Unity/)。
