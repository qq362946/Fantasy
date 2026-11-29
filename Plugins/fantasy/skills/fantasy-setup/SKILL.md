---
name: fantasy-setup
description: 新建或接入 Fantasy 项目的完整流程：给 .NET 解决方案加服务器或 .NET 客户端项目，安装 NuGet 包（或源码引用），写入口和初始化程序集，生成 Fantasy.jsonc，搭建协议目录和导出脚本，最后跑通“服务器启动 + 客户端连上”。用户说“用 Fantasy 建一个游戏服务器”“把 Fantasy 接到我的项目里”“从零搭服务器和客户端”“装一下 Fantasy”“项目结构怎么搭”时使用，用户说 Fantasy、fantasy、Fantasy-Next、FantasyNext 都算。Unity 客户端的接入用 fantasy-unity；写具体功能时用 fantasy 和 fantasy-add-message。
---

# 搭建 Fantasy 项目

照这个流程把项目从零搭到“服务器能启动、客户端能连上”。框架的概念和规则见 fantasy skill，本文引用的细节文档都在 `../fantasy/references/` 下。

## 0. 先弄清楚这几件事

先看项目现状，看不出来的再问用户，**不要替用户决定会长期影响项目的事**：

- 要搭什么：服务器、.NET 客户端（机器人、压测、工具、WPF/WinForms 程序），还是两者都要。Unity 客户端转去用 fantasy-unity。
- 新建项目，还是接入已有的解决方案。已有项目就不要新建、不要改名、不要覆盖已有文件（尤其是已有的 `Fantasy.jsonc`）。
- 安装方式：默认用 NuGet；只有用户要调试或修改框架源码时才用源码引用（照 `install-source.md` 做）。
- 项目和程序集叫什么。程序集名决定了初始化类的名字，后面要用到。

## 1. 检查环境

```bash
dotnet --version            # 需要 10.0 或更高
grep -rn "Fantasy-Next\." --include=*.csproj .   # 看是不是已经装过
```

- 目标框架要是 `net10.0` 或 `net11.0`。
- 同一个项目及其依赖链上只能引用一个 Fantasy 包：服务器项目装 `Fantasy-Next.Server`，客户端项目装 `Fantasy-Next.DotNet`，不要混装。
- 业务拆成多个项目（入口 → Hotfix → Model）时，只在最底层的项目装一次包，上层通过项目引用间接获得。

## 2. 服务器

```bash
dotnet new console -n MyGame.Server -f net10.0     # 已有项目就跳过
cd MyGame.Server
dotnet add package Fantasy-Next.Server
```

确认 csproj 里有 `<ImplicitUsings>enable</ImplicitUsings>`（生成的代码依赖隐式 using）。包会自动定义 `FANTASY` 符号、带上源码生成器，不用手改 csproj。

`Program.cs` 写成这样：

```csharp
using Fantasy.Generated;

// 初始化类名 = 程序集名里的 . 和 - 换成 _，再加 _AssemblyInitializer。
// 程序集名默认是 csproj 文件名；csproj 里写了 <AssemblyName> 的以它为准。MyGame.Server → MyGame_Server_AssemblyInitializer
await new MyGame_Server_AssemblyInitializer().Initialize();
Fantasy.Host.Run(args);
```

**拆成多个程序集时，每个程序集都要在 `Host.Run` 之前各调用一次自己的 `Initialize()`**，入口项目要引用这些类库。漏掉的程序集里的处理器、事件、实体系统都会静默失效。

构建一次：项目目录会出现 `Fantasy.jsonc` 和 `Fantasy.schema.json`。默认配置是一台机器、一个进程、Gate（TCP 20000）+ Map + Chat，本地开发不用改。数据库只声明了没写连接串，不装 MongoDB 也能跑。各字段的含义见 `configuration.md`，入口的细节见 `startup-server.md`。

```bash
dotnet run    # 看到 "Process:1 Startup Complete SceneCount:N" 就是启动成功，Gate 在 127.0.0.1:20000 等连接
```

## 3. .NET 客户端

```bash
dotnet new console -n MyGame.Client -f net10.0
cd MyGame.Client
dotnet add package Fantasy-Next.DotNet
```

按程序类型选启动方式，代码模板见 `startup-dotnet-client.md`：

- **控制台**（机器人、压测、工具）：所有代码写在 `Fantasy.Client.Run(async () => { ... })` 里，先 `await new MyGame_Client_AssemblyInitializer().Initialize()`，再 `Session.Connect("127.0.0.1:20000", NetworkProtocolType.TCP)`。
- **WPF / WinForms**：启动时 `Fantasy.Client.Start()`，退出时 `Fantasy.Client.CloseAsync().GetAwaiter().GetResult()`，不要用 `Client.Run`（它会占住当前线程）。

连接用的协议要和服务器 Gate 的 `outer.protocol` 一致。

## 4. 协议目录与导出

客户端和服务器靠 `.proto` 定义的协议通信，先把目录和导出命令搭好，后面加消息就用 fantasy-add-message。

1. 在解决方案根目录建协议目录：

   ```text
   NetworkProtocol/
   ├── Outer/Gate.proto      # 第一行写 option (NetworkProtocol) = "Gate";
   ├── Inner/                # 内网协议，可以先空着，但目录必须存在
   └── RoamingType.conf      # 内容写 []
   ```

2. **准备导出工具**。ProtocolExport 不在 NuGet 包里，它在框架仓库的 `Tools/ProtocolExport/`（用 `dotnet run` 运行，需要 .NET 10 SDK），也可以用仓库里的 `build-app.sh` 打包成可执行程序。按顺序找：
   1. 在用户的电脑上找：项目里已有的导出脚本、`launchSettings.json`，或本地的框架仓库里的 `Tools/ProtocolExport/`。
   2. 找不到就问用户：手上有没有导出工具，放在哪里。
   3. 用户没有：告诉用户去框架的 GitHub 仓库（https://github.com/qq362946/Fantasy）下载。能上网的话，先去仓库的 Releases 页面看有没有打包好的导出工具，有就把下载链接给用户；没有就让用户下载仓库源码，用里面的 `Tools/ProtocolExport/`。请用户下载好后告诉你放在哪里，再继续写导出脚本。

   下载和克隆由用户自己做，你不要替用户下载。在用户给出路径之前，导出脚本里的工具路径先留占位符，并在交付时说明。
3. 在解决方案根目录写一个导出脚本（比如 `export-protocol.sh`），把路径固定下来：

   ```bash
   #!/usr/bin/env bash
   # 改了 .proto 之后运行，客户端和服务器的生成代码一起更新
   cd "$(dirname "$0")"
   dotnet run --project <ProtocolExport 工程路径>/ProtocolExport.csproj -- \
     -p NetworkProtocol \
     -o s:cs=MyGame.Server/Generate/NetworkProtocol \
     -o c:cs=MyGame.Client/Generate/NetworkProtocol
   ```

   相对路径以当前工作目录为准，所以脚本先 `cd` 到自己所在的目录。导出的参数和输出文件见 `protocol-export.md`。

4. 生成的 `Generate/` 目录不要手改；`NetworkProtocol/` 下导出时产生的 `Outer.Cache`、`Inner.Cache` 要提交到版本库。

## 5. 跑通

1. 两个项目都构建一次。
2. 启动服务器，等到 `Startup Complete`。
3. 运行客户端，能连上就说明链路通了。服务器日志、客户端日志都没有异常。

失败时先看：初始化类名是不是按程序集名换算的；客户端协议和地址是否与 Gate 的 `outer` 一致；`Fantasy.jsonc` 是不是被复制到了输出目录（运行时读的是输出目录里那份）。

## 6. 交付时告诉用户

- 新建和修改了哪些文件；
- 还要用户自己做的事（比如在 IDE 里设置启动项目、准备导出工具、配置数据库连接串）；
- 哪些步骤没验证（比如没装 .NET SDK、没跑起来）。

下一步：加第一条消息用 fantasy-add-message；配置多机多进程看 `configuration.md` 和 `command-line.md`。
