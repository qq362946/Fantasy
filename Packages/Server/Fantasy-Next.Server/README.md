# Fantasy-Next.Server

Fantasy-Next 的服务器框架，基于 .NET 10/11，用来开发分布式游戏服务器。配套的 .NET 客户端是 `Fantasy-Next.DotNet`。

## 功能

- **网络**：TCP、KCP、WebSocket、HTTP（基于 ASP.NET Core），进程内的 Scene 之间走本地通道。
- **Scene 与实体**：服务器按 Scene 划分（Gate、Map 等），每个 Scene 单线程运行，用 Entity + 组件组织逻辑。
- **消息处理**：消息处理器、RPC 请求响应、服务器之间的内部通信。
- **漫游与传送**：客户端消息经 Gate 转发到所在的 Map，玩家在 Map 之间传送时消息按顺序排队、不丢失。
- **数据库**：MongoDB，按 World 配置。
- **服务发现**：默认使用配置表，可以通过 `Host.AddSceneDiscovery` 接入注册中心。
- **序列化**：MemoryPack、ProtoBuf。
- **源码生成器**：随包附带，编译时自动生成协议、消息处理器、实体系统的注册代码，不使用运行时反射。

## 安装

```bash
dotnet add package Fantasy-Next.Server
```

安装后包会自动处理这几件事：

- 给项目加上 `FANTASY` 编译符号，源码生成器只在定义了它的项目里生成代码。
- 安装并还原包后，在入口项目（`OutputType` 为 `Exe`/`WinExe`）目录执行 `dotnet msbuild -t:FantasyInitConfig`，即可在编译前创建 `Fantasy.jsonc` 和 `Fantasy.schema.json`。也可以直接构建项目，首次构建会自动创建这两个文件。编译和发布时会把 `Fantasy.jsonc` 复制到输出目录。
  - 已存在的 `Fantasy.jsonc` 不会被覆盖；`Fantasy.schema.json` 会随包版本更新，用于编辑器补全和检查。
  - 在 csproj 里写 `<FantasyCopyConfig>true</FantasyCopyConfig>` 或 `false` 可以强制打开或关闭复制。
- 只间接引用这个包的类库（比如 Hotfix 引用 Entity）同样能使用源码生成器。

## 快速开始

```csharp
using Fantasy.Generated;

// 注册源码生成器生成的代码，必须最先调用。类名是“程序集名_AssemblyInitializer”。
await new Server_AssemblyInitializer().Initialize();
Fantasy.Host.Run(args);
```

在 `Fantasy.jsonc` 里配置 World、机器、进程和 Scene，启动时默认读取输出目录下的 `Fantasy.jsonc`。

一个消息处理器：

```csharp
[Message("Gate")]
public sealed class C2G_TestMessageHandler : Message<C2G_TestMessage>
{
    protected override async FTask Run(Session session, C2G_TestMessage message)
    {
        Log.Debug($"收到 {message}");
        await FTask.CompletedTask;
    }
}
```

完整示例（服务器 + 客户端，包含漫游、传送、Scene 生命周期）和协议导出工具见仓库：
https://github.com/qq362946/Fantasy
