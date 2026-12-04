# 源码生成器

框架的源码生成器（`Fantasy-Next.SourceGenerator`）在**编译期**扫描程序集，找出所有要被框架发现的类型，生成注册代码，再把它们汇总进一个初始化类。运行时调用这个初始化类就能注册，不用反射扫描，所以启动快，也能做 Native AOT 发布。注册的过程见 [程序集](02-Assembly.md)。

```text
编译期：扫描程序集                                     运行时
  [NetworkProtocol] 协议          → 序列化、OpCode、响应类型的注册器
  [Message] 消息处理器            → 处理器注册器                    await new MyGame_Server_AssemblyInitializer().Initialize()
  [Event] 事件处理器              → 事件注册器              ──▶       → 框架的各个调度器合并这些注册信息
  [Entity] 实体系统、Entity 子类  → 实体系统注册器
  [Collectible] 类                → Collectible 注册器
  → 汇总成 程序集名_AssemblyInitializer（命名空间 Fantasy.Generated）
```

## 1. 生成条件

一个项目要生成注册代码，三个条件都要满足：

- **定义了 `FANTASY` 编译符号**：通过 NuGet 引用 `Fantasy-Next.Server` 时，包会自动加上（直接引用和间接引用都会）。
- **引用了 `Fantasy-Next.Server`**。
- **没有标 `[assembly: DisableSourceGenerator]`**，见第 4 节。

通过 NuGet 安装时，生成器作为 analyzer 随包提供，什么都不用配。通过源码引用时，要自己加 `FANTASY` 符号和生成器引用，见 [通过源码安装](../00-Installation/02-Source.md#2-net-项目)。

> **注意**：自己写 `DefineConstants` 时，写成 `$(DefineConstants);FANTASY`。写成 `TRACE;FANTASY` 会覆盖掉原有的符号，比如 Debug 下的 `DEBUG`。

找不到 `XXX_AssemblyInitializer` 这个类时，依次检查：`FANTASY` 有没有定义；源码引用时有没有以 `OutputItemType="Analyzer"` 引用生成器；有没有 `using Fantasy.Generated;`；类名是不是按程序集名换算的（`My-Game.Server` 对应 `My_Game_Server_AssemblyInitializer`）；程序集里是不是标了禁用特性。

## 2. 生成了什么

生成的类都在命名空间 `Fantasy.Generated`，类名统一是“程序集名_标记”，程序集名里的 `-` 和 `.` 换成 `_`。业务代码只会直接用到其中的初始化类 `XXX_AssemblyInitializer`，其余的注册器由它交给框架的调度器：

| 注册器 | 来源 | 使用者 |
|--------|------|--------|
| ProtoBuf 序列化、OpCode、响应类型 | `[NetworkProtocol]` 协议类 | 序列化与消息分发 |
| `MessageHandlerRegistrar` | `[Message]` 处理器 | 消息分发 |
| `EventRegistrar` | `[Event]` 事件处理器 | 事件调度器 |
| `EntitySystemRegistrar` | `[Entity]` 实体系统、所有 `Entity` 子类 | 实体系统调度器、实体工厂 |
| `CollectibleRegistrar` | `[Collectible]` 类 | `AssemblyManifest.GetCollectedTypes` / `CreateCollected` |

想看生成出来的代码，在项目里加 `<EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>`，生成的文件会输出到 `obj/` 下。

生成器是 Roslyn 增量生成器：改了和生成结果无关的代码时，生成步骤全部走缓存；改了一个实体时，只重新生成这个实体自己那一份。

## 3. 编译期报错

实体相关的问题，生成器会在编译期就报错，不用等到运行时才失败：

| 编号 | 含义 | 详见 |
|------|------|------|
| `FANTASY001` | 打开了 `[EntitySerialize]` 的 `MemoryPack` 或 `Transfer`，但没标 `[MemoryPackable]` 或没声明 `partial` | [Entity · 序列化](../04-CoreSystems/01-Entity.md#7-序列化entityserialize) |
| `FANTASY002` | `[EntitySerialize]` 一个用途都没打开 | 同上 |
| `FANTASY003` | 实体的某个成员类型不能保存到数据库，换成支持的类型，或标 `[BsonIgnore]` | [数据库](../02-Server/05-Database.md#3-让实体可以保存) |
| `FANTASY004` | `[SeparateTable]` 用在了不满足条件的实体上 | [数据库 · 分表](../02-Server/05-Database.md#6-分表separatetable) |

## 4. 禁用源码生成

某个程序集引用了 `Fantasy-Next.Server`（因此有了 `FANTASY` 符号），但不想为它生成任何注册代码时，在它的任意一个文件里加上：

```csharp
// 特性只能用在程序集上。源码里它的 XML 注释写的命名空间（Fantasy.SourceGenerator.Attributes）是错的，以这里为准。
[assembly: Fantasy.SourceGenerator.DisableSourceGenerator]
```

禁用后**不会生成初始化类**，这个程序集里的 `[Message]`、`[Event]`、`[Entity]` 系统、实体类型、`[Collectible]` 类都不会注册，只对不含这些内容的程序集使用。

## 5. Native AOT

框架的注册全部来自生成的代码，不依赖运行时反射，这是能做 Native AOT 发布的前提。下面的配置就是 AOT 业务项目的最小配置：

```xml
<PropertyGroup>
  <OutputType>Exe</OutputType>
  <TargetFramework>net10.0</TargetFramework>
  <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
  <DefineConstants>$(DefineConstants);FANTASY</DefineConstants>
  <PublishAot>true</PublishAot>
  <TrimmerSingleWarn>false</TrimmerSingleWarn> <!-- 每条裁剪 / AOT 警告单独列出，方便定位 -->
</PropertyGroup>
```

```bash
# 发布（没有 clang 的机器加 -p:CppCompilerAndLinker=gcc），运行后退出码等于失败的检查数
dotnet publish Tests/AotCheck/AotCheck.csproj -c Release -r <rid> -o Tests/AotCheck/out
Tests/AotCheck/out/AotCheck

# 同一个程序也可以在 JIT 下跑，用来区分“AOT 才有的问题”和“本来就有的问题”
dotnet run --project Tests/AotCheck/AotCheck.csproj
```

它覆盖了实体、组件、实体系统、MemoryPack 和 Bson 序列化、数据库 Lambda 条件的翻译、MongoDB 读写、`MongoDatabaseLifecycle`。**网络、HTTP、漫游没有经过这个检查**，其中 HTTP 服务基于 ASP.NET Core MVC 控制器，ASP.NET Core 官方不支持 MVC 在 Native AOT 下运行。Native AOT 下也不能[热重载](04-HotReload.md)。

客户端的生成器是单独的：.NET 客户端是 `Fantasy-Next.DotNet.SourceGenerator`，Unity 客户端是包内自带的生成器，都只生成网络相关的注册代码。Unity 的实体包 `com.fantasy.next.unity.entitas` 另有自己的生成器，只生成实体系统的注册代码（`<程序集名>_EntitySystemRegistrar`），同样只处理定义了 `FANTASY` 的程序集，见 [Unity 客户端的实体系统](../04-CoreSystems/08-UnityEntity.md)。

## 相关文档

- [程序集](02-Assembly.md)：初始化、`[Collectible]`、`IAssemblyLifecycle`
- [热重载](04-HotReload.md)
- [通过源码安装](../00-Installation/02-Source.md)：源码引用时的生成器配置
