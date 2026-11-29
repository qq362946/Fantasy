# Fantasy 框架演示（DotNet）

一个服务器 + 一个控制台客户端，演示框架的主要功能。每个例子都会打印它在演示什么、发了什么、收到了什么，
并自动核对结果，所以它同时也是框架的冒烟测试。

## 运行

先启动服务器，再运行客户端（两个终端）：

```bash
cd Server && dotnet run
```

```bash
cd Client && dotnet run          # 运行全部例子
cd Client && dotnet run -- 9 10  # 只运行 9 号和 10 号例子
```

客户端有例子失败时退出码为 1。

## 服务器结构（Server/Fantasy.jsonc）

| Scene | 编号 | 作用 |
|-------|------|------|
| Gate  | 1 | 唯一对客户端开放（端口 20000），负责把漫游消息转发给 Map |
| Map   | 2 | 地图，漫游路由默认打开在这里 |
| Chat  | 3 | 未使用 |
| Map   | 4 | 第二个地图，传送的目标 |

## 例子与代码对照

| 例子 | 客户端 | 服务器 |
|------|--------|--------|
| 1–4 请求响应、单向消息、枚举、推送 | `Client/Examples.cs` 基础消息 | `Server/Handler/Outer/C2G_*.cs` |
| 5 Gate → Map 内部通信 | 同上 | `Server/Handler/Inner/` |
| 6–8 漫游请求、漫游单向消息、Map 推送 | `Client/Examples.cs` 漫游 | `Server/Handler/Outer/Roaming/` |
| 9–10 传送、传送中发消息 | 同上 | `C2M_TestRoamingRequestHandler.cs`（调用 Terminus.Transfer）、`MapTerminusLifecycle.cs`（传送回调） |
| 11 Scene 生命周期 | `Client/Examples.cs` 基础消息 | `Server/Handler/MapSceneLifecycle.cs`（OnCreate 加载数据、OnDestroy 保存）、`Server/Handler/Demo/MapState.cs`、`Server/Handler/Inner/G2M_TestRequest.cs` |

Scene 生命周期（例子 11）：继承 `SceneLifecycle`、标上 `[Collectible("Map")]`。`OnCreate` 在 Map 初始化完成后、开始监听之前执行，框架等它完成，
所以之后的消息处理器总能拿到它准备的数据；`OnDestroy` 在 Map 关闭时最先执行，这时网络、定时器、数据库都还能用。
按 Scene 保存的状态放在 Scene 的组件上（这里是 `MapState`），不放在生命周期类的字段里：生命周期的实例每次调用时重新创建。

为了不额外定义协议，Gate 的 `C2G_TestRequest` 用 Tag 作为演示命令（`echo:`、`push`、`result:`、`peer:`、`roaming-open`），
见 `Server/Handler/Outer/C2G_TestRequestHandler.cs`。真实项目里打开漫游路由通常在登录成功后由服务器自己完成。

传送中发消息（例子 10）的过程：Map 2 在 `OnTransferOut` 里先推送"传送开始"，再等 1 秒模拟保存数据。
客户端收到通知后发出的消息会在 Gate 排队，传送完成后按发送顺序送到 Map 4。

## 修改协议

协议定义在 `Tools/ProtocolExport/NetworkProtocol`，改完后用 ProtocolExport 重新导出：

```bash
cd Tools/ProtocolExport/ProtocolExport
dotnet run
```

导出参数在 `Tools/ProtocolExport/ProtocolExport/Properties/launchSettings.json` 里，会同时导出到 DotNet 和 Unity 两个 Demo 的客户端和服务器。
只想导出这个 Demo 时，可以直接传参数（这时不会使用 launchSettings.json 里的参数）：

```bash
dotnet run -- -p ../NetworkProtocol -o c:cs=../../../Demo/DotNet/Client/Generate/NetworkProtocol -o s:cs=../../../Demo/DotNet/Server/Generate/NetworkProtocol
```
