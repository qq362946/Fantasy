<!-- 由 Docs/03-Networking/02-ProtocolExport.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 协议导出工具

写好的 `.proto` 协议（写法见 [网络协议定义](protocol.md)）要导出成 C# 代码，分别放进客户端和服务器工程。导出有两种方式，用的是同一套解析、校验和生成逻辑，结果完全一致：

- **ProtocolExport**：命令行工具，适合写进脚本或 CI。
- **ProtocolEditor**：桌面编辑器，带语法高亮、补全和实时校验，点一下就能导出。

生成的代码编译时再交给框架的源码生成器，完成协议注册和序列化，运行时没有反射。

## 1. 命令行导出

ProtocolExport 是一个 .NET 10 控制台程序，在 `Tools/ProtocolExport/ProtocolExport/`：

```bash
cd Tools/ProtocolExport/ProtocolExport

# -p 协议根目录（包含 Outer/、Inner/、RoamingType.conf）
# -o 目标:语言=输出目录，可以写多个。相对路径以当前工作目录为准，输出目录不存在会自动创建。
#   目标 c = 客户端：只导出 Outer，额外生成发送扩展方法 OuterMessageHelper.cs
#   目标 s = 服务器：导出 Outer + Inner + RoamingType.cs
#   语言目前只有 cs，对应 Templates/cs/ 下的 Scriban 模板。想生成别的语言，就照着写一套模板放进 Templates/<语言>/
dotnet run -- -p ../NetworkProtocol \
  -o c:cs=../../../Demo/DotNet/Client/Generate/NetworkProtocol \
  -o s:cs=../../../Demo/DotNet/Server/Generate/NetworkProtocol
```

- **默认参数**：不带参数直接 `dotnet run`，或在 Rider / Visual Studio 里运行时，用的是 `Properties/launchSettings.json` 里的参数（仓库默认导出到 DotNet 和 Unity 两个 Demo）。用到自己的项目时，改那里的 `-p` 和 `-o` 就行。其中 `workingDirectory` 只在 IDE 里生效，命令行下要先 `cd` 到工程目录。
- **出错不留半套输出**：全部校验通过后才写缓存和代码。失败时打印 `errors: ...`，退出码为 1。校验类错误（重名、缺响应名、编号冲突等）一次全部列出；语法错误（字段格式、`map` 格式、`NetworkProtocol` 声明等）遇到第一处就停。
- **生成的文件每次都会覆盖**：不要手改，要扩展就写 `partial class` 放在别的文件里。客户端和服务器的输出目录不能是同一个，否则会互相覆盖。

团队里有人不想装 .NET SDK 时，可以打包成可执行程序：

```bash
cd Tools/ProtocolExport
./build-app.sh              # 打包 osx-arm64 / osx-x64 / win-x64 / win-arm64 / linux-x64
./build-app.sh linux-x64    # 只打包指定平台
# 产物在 ProtocolExport/bin/Release/app/，每个平台一个目录和一个 zip。目标机器要装 .NET 运行时。
# macOS 下载后被系统拦截时，在解压目录执行 xattr -dr com.apple.quarantine .
```

## 2. 生成的文件

| 文件 | 客户端 | 服务器 | 内容 |
|------|:------:|:------:|------|
| `OuterOpcode.cs`、`OuterEnum.cs`、`OuterMessage.cs` | ✅ | ✅ | Outer 的 OpCode 常量、枚举、消息类 |
| `OuterMessageHelper.cs` | ✅ | | 每条能发给服务器的协议一个 `Session` 扩展方法 |
| `InnerOpcode.cs`、`InnerEnum.cs`、`InnerMessage.cs` | | ✅ | Inner 的 OpCode 常量、枚举、消息类 |
| `RoamingType.cs` | | ✅ | 漫游类型常量，如 `RoamingType.MapRoamingType` |

所有生成代码都在 `namespace Fantasy` 下。输出目录里是普通的 `.cs` 文件，放在工程目录下就会被编译。通过 NuGet 安装框架时什么都不用做；通过源码安装时，项目要单独引用源码生成器，见 [通过源码安装](install-source.md#2-net-项目)。

## 3. OpCode 与缓存文件

导出工具给每条带接口的消息分配一个唯一的编号 OpCode，网络上按 OpCode 识别是哪条消息。分配结果保存在协议目录的 `Outer/Outer.Cache` 和 `Inner/Inner.Cache` 里，保证多次导出时编号不变：

- 缓存里已有的消息**沿用原来的 OpCode**，新消息取一个没被占用的值。删掉的消息会从缓存移除，它的 OpCode 之后可能分给新消息。
- 缓存**按消息名对应**：重命名等于删一条、加一条，会得到新的 OpCode。
- **`.Cache` 要和 `.proto` 一起提交到版本库**。删掉缓存重新导出，OpCode 可能全部变化，客户端和服务器要同时更新。客户端和服务器的 OpCode 对不上，就是两边用的不是同一次导出的结果。

> **注意**：缓存只看名字，不看接口类型。把一条消息从 `IMessage` 改成 `IRequest`，或改成 `IRoamingMessage` 后，它还会沿用旧 OpCode，而 OpCode 里记录的还是旧类型，运行时会按旧类型分发，消息处理错乱。改接口时要先从 `.Cache` 里删掉这条消息（或者给消息改名），再重新导出，两端一起更新。

## 4. 使用生成的代码

以 [网络协议定义](protocol.md) 里的登录协议为例。消息类都从对象池创建：

```csharp
var request = C2G_LoginRequest.Create();  // 从对象池租一个。纯数据类的 Create() 没有参数
request.Account = "hero";
// AutoReturn 默认为 true：框架发送或处理完后自动回收，不用你管。
// 自己调用 Dispose() 会清空所有字段并归还对象池。类都是 partial，可以在别的文件里加成员。
```

**客户端**用 `OuterMessageHelper` 里生成的扩展方法发送，方法名就是协议名，字段按声明顺序变成参数：

```csharp
// 请求：等待并直接返回具体的响应类型。响应用完 Dispose 归还对象池，这里用 using
using var response = await session.C2G_LoginRequest("hero");
if (response.ErrorCode != 0) return;

// repeated / map 参数是 IEnumerable，内容会拷贝进消息自己的集合；
// repeatedList / repeatedArray / bytes 参数直接赋值给消息，传进去之后调用方不要再改它。
// 参数和 C# 关键字重名时加 @，和 session、message、request、item 重名时加 _。
// 以 X2C_ 开头的推送消息、响应和纯数据类不生成方法。

// 每个请求还有一个接收现成请求对象的重载；不用扩展方法时也可以直接 session.Send / session.Call
using var r = (G2C_LoginResponse)await session.Call(request);
```

**服务器**处理外网协议，`[Message]` 指定在哪种 Scene 上处理，泛型参数就是生成的消息类：

```csharp
[Message("Gate")]
public sealed class C2G_LoginRequestHandler : MessageRPC<C2G_LoginRequest, G2C_LoginResponse>
{
    protected override async FTask Run(Session session, C2G_LoginRequest request, G2C_LoginResponse response, Action reply)
    {
        response.PlayerId = 1;            // 响应对象由框架创建，填好字段即可，Run 结束后自动回复
        session.Send(G2C_Kick.Create());  // 主动推送一条消息给客户端
        await FTask.CompletedTask;
    }
}
```

**服务器之间**用内网协议：

```csharp
var mapPeerId = Config.Server.GetSceneBySceneType("Map")[0].PeerId;
await scene.Send(mapPeerId, G2M_TestEmptyMessage.Create());                                         // 单向
var result = await scene.Call(mapPeerId, new G2M_TestRequest { Tag = "ping" });              // 请求
if (result.ErrorCode == 0 && result is M2G_TestResponse response) { /* 先查 ErrorCode 再取具体类型，原因见服务器间通信一文 */ }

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

协议在服务器上没有被处理时，先确认协议文件的 `option (NetworkProtocol)` 包含处理它的 Scene 类型，以及服务器用的是最新导出的代码。处理器的完整写法见 [消息处理器](message-handler.md)，收发细节见 [Session 与客户端通信](session.md) 和 [服务器间通信](inner-messaging.md)。

## 5. ProtocolEditor

`Tools/ProtocolEditor` 是一个桌面编辑器，直接引用 ProtocolExport 工程，导出结果和命令行完全一致。比命令行多的是：

- `.proto` 语法高亮、接口补全、查找替换；
- 实时检查，包括导出工具不查的问题：响应名是否存在、RoamingType 是否定义、Outer 和 Inner 是否重名；
- 用表格编辑 `RoamingType.conf`，在界面里配置多个导出目标，设置保存在工作区的 `ProtocolEditor.json`。

```bash
dotnet run --project Tools/ProtocolEditor/ProtocolEditor.csproj   # 需要 .NET 10 SDK
```

启动后打开协议根目录作为工作区，比如 `Tools/ProtocolExport/NetworkProtocol`，缺少 `Outer`、`Inner`、`RoamingType.conf` 时可以一键创建。保存 `Ctrl+S`，导出 `F5`。

要发给团队成员，可以执行 `Tools/ProtocolEditor/build-app.sh [平台]` 打包。产物在 `Tools/ProtocolEditor/bin/Release/app/`，macOS 生成 `.app`，目标机器要装 .NET 运行时。

## 相关文档

- [网络协议定义](protocol.md)
- [Session 与客户端通信](session.md)
- [消息处理器](message-handler.md)
- [服务器间通信（PeerMessenger）](inner-messaging.md)
- [对象池与内存](object-pool.md)
