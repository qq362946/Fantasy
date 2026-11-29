# Fantasy-Next.DotNet

Fantasy-Next 的 .NET 客户端，用来连接 `Fantasy-Next.Server` 服务器。适用于控制台程序、机器人、压测工具和测试。Unity 客户端另有单独的包。

## 功能

- **网络**：TCP、KCP、WebSocket，带心跳和超时检测。
- **消息**：请求响应、单向消息、接收服务器推送，以及通过 Gate 发送漫游消息。
- **单线程写法**：`Client.Run` 让每次 `await` 之后都回到同一个线程，写法和单线程程序一样。
- **序列化**：MemoryPack、ProtoBuf，和服务器使用同一套协议。
- **源码生成器**：随包附带，编译时自动生成协议和消息处理器的注册代码。

## 安装

```bash
dotnet add package Fantasy-Next.DotNet
```

包会自动给项目加上 `FANTASY` 编译符号，源码生成器只在定义了它的项目里生成代码。只间接引用这个包的项目同样能使用源码生成器。

## 快速开始

```csharp
using Fantasy;
using Fantasy.Generated;

Fantasy.Client.Run(async () =>
{
    // 注册源码生成器生成的代码，必须最先调用。类名是“程序集名_AssemblyInitializer”。
    await new Client_AssemblyInitializer().Initialize();

    var session = await Session.Connect("127.0.0.1:20000", NetworkProtocolType.TCP);
    // 用 session 收发消息……
});
```

完整示例和协议导出工具见仓库：
https://github.com/qq362946/Fantasy
