# 通过源码安装

直接引用 Fantasy-Next 源码，适合需要调试或修改框架的人。只是使用框架，请看 [通过包管理器安装](01-Package.md)，版本要求也见那篇。

## 1. 克隆仓库

```bash
git clone https://github.com/qq362946/Fantasy.git FantasyNext
```

克隆到哪里都可以。下文假设目录结构如下，`FantasyNext/` 与你的解决方案目录同级：

```text
Work/
├── FantasyNext/                  ← 克隆的框架仓库
└── MyGame/                       ← 你的解决方案
    ├── MyGame.sln
    └── MyGame.Server/
        └── MyGame.Server.csproj
```

> **注意**：下文中出现的 `..\..\FantasyNext\` 都是按上面这个结构写的，表示从 `MyGame.Server.csproj` 所在目录往上两级到 `Work/`，再进入 `FantasyNext/`。你的目录结构不同时，要改成**从你自己的 csproj 所在目录到克隆目录**的相对路径。例如仓库克隆在 `MyGame/ThirdParty/FantasyNext`，就写成 `..\ThirdParty\FantasyNext\`。

## 2. .NET 项目

框架和源码生成器在仓库中的位置：

| | 框架项目 | 源码生成器项目 |
|--|----------|----------------|
| 服务器 | `Packages\Server\Fantasy-Next.Server\Fantasy-Next.Server.csproj` | `Packages\Server\Fantasy-Next.SourceGenerator\Fantasy-Next.SourceGenerator.csproj` |
| .NET 客户端 | `Packages\Client\DotNet\DotNet\Fantasy-Next.DotNet.csproj` | `Packages\Client\DotNet\DotNet.SourceGenerator\Fantasy-Next.DotNet.SourceGenerator.csproj` |

每个直接或间接引用框架的项目（例如 Entity、Hotfix 这类类库）都这样配置。以服务器为例，客户端换成上表中客户端的两个项目：

```xml
<PropertyGroup>
  <ImplicitUsings>enable</ImplicitUsings>
  <DefineConstants>$(DefineConstants);FANTASY</DefineConstants>
  <!-- 从本 csproj 所在目录到克隆目录的相对路径，按你的目录结构修改，末尾保留 \ -->
  <FantasyNextRoot>..\..\FantasyNext\</FantasyNextRoot>
</PropertyGroup>

<ItemGroup>
  <ProjectReference Include="$(FantasyNextRoot)Packages\Server\Fantasy-Next.Server\Fantasy-Next.Server.csproj" />
  <ProjectReference Include="$(FantasyNextRoot)Packages\Server\Fantasy-Next.SourceGenerator\Fantasy-Next.SourceGenerator.csproj"
                    OutputItemType="Analyzer"
                    ReferenceOutputAssembly="false"
                    SetTargetFramework="TargetFramework=netstandard2.0" />
</ItemGroup>
```

已通过其他项目间接引用框架的类库，可以省略第一行框架项目的引用，但 `FANTASY` 和生成器引用不能省。漏配不会报错，只是这个程序集的协议和消息处理器不会注册。Debug/Release 条件组里单独写了 `DefineConstants` 的，也要加上 `FANTASY`。

`FantasyNextRoot` 只是为了让你只改一处路径，`Packages\...` 后面的部分是仓库内的固定位置，不要改。各项目目录深度不同时，每个 csproj 的 `FantasyNextRoot` 要分别按自己的位置写。

完整示例见 [`Demo/DotNet/Server/Server.csproj`](../../Demo/DotNet/Server/Server.csproj) 和 [`Demo/DotNet/Client/Client.csproj`](../../Demo/DotNet/Client/Client.csproj)。

### 服务器入口项目：配置文件

1. 把仓库里的 `Packages/Server/Config/Fantasy.jsonc` 复制到项目目录，`$schema` 改成从 `Fantasy.jsonc` 所在目录到仓库里 `Packages/Server/Config/Fantasy.schema.json` 的相对路径（按上面的目录结构是）：

   ```jsonc
   "$schema": "../../FantasyNext/Packages/Server/Config/Fantasy.schema.json",
   ```

2. 在 csproj 中让它复制到输出目录：

   ```xml
   <ItemGroup>
     <None Update="Fantasy.jsonc">
       <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
       <CopyToPublishDirectory>PreserveNewest</CopyToPublishDirectory>
     </None>
   </ItemGroup>
   ```

构建通过，且输出目录里有 `Fantasy.jsonc`，即安装完成。

## 3. Unity 项目

在 `Packages/manifest.json` 的 `dependencies` 里用本地路径引用。路径从 Unity 项目的 `Packages/` 目录算起，按你的实际位置修改：

```json
"com.fantasy.next.unity": "file:../../FantasyNext/Packages/Client/Unity"
```

保存后回到 Unity 编辑器。依赖解析完成后，在 Unity 自动更新的 `Packages/packages-lock.json` 中查看对应条目，确认 `source` 为 `"local"`，`version` 与上面的本地路径一致。

```json
"com.fantasy.next.unity": {
  "version": "file:../../FantasyNext/Packages/Client/Unity",
  "depth": 0,
  "source": "local",
  "dependencies": {
    "com.unity.nuget.newtonsoft-json": "3.2.1"
  }
}
```

使用 Git 时，将更新后的 `packages-lock.json` 与 `manifest.json` 一起提交。

之后注册程序集的步骤与包管理器方式相同，见 [通过包管理器安装 · Unity 客户端](01-Package.md#unity-客户端)。

要用可选的实体系统时，再加一行（它依赖上面的 `com.fantasy.next.unity`），用法见 [Unity 客户端的实体系统](../04-CoreSystems/08-UnityEntity.md)：

```json
"com.fantasy.next.unity.entitas": "file:../../FantasyNext/Packages/Client/Unity.Entitas"
```

## 4. 升级

在克隆目录执行 `git pull`，再重新构建（Unity 回到编辑器会自动重新编译）。你的 `Fantasy.jsonc` 不会变，新版本新增的字段对照仓库里的 `Packages/Server/Config/Fantasy.jsonc` 补上。

## 让 AI 帮你安装

在项目根目录把下面这段发给 AI 编程助手，它会读本文并照着完成安装：

```text
阅读 Fantasy-Next 源码安装文档 https://github.com/qq362946/Fantasy/blob/main/Docs/00-Installation/02-Source.md，按文档以源码方式为当前项目接入或升级 Fantasy-Next：
1. 先检查：这是 .NET 项目还是 Unity 项目，SDK 或 Unity 版本是否满足文档要求，是否已经引用了 Fantasy-Next（NuGet、OpenUPM 或源码）。
2. 没有源码仓库就问我放在哪里，再 git clone；已有就 git pull 升级。已通过 NuGet 或 OpenUPM 安装的，先问我是否换成源码引用。
3. 按文档修改项目，路径一律用相对路径，已有的引用和配置不要重复添加。不要新建项目，不要覆盖已有的 Fantasy.jsonc，不要改框架仓库里的代码。
4. 完成后构建验证，告诉我改了哪些文件，以及还有哪些步骤要我在 IDE 或 Unity 里手动完成。
```

## 下一步

- [启动服务器](../01-Startup/01-Server.md)：用默认配置把服务器跑起来，并理解配置为什么这样写。
- [启动 .NET 客户端](../01-Startup/02-DotNetClient.md) / [启动 Unity 客户端](../01-Startup/03-Unity.md)：连上服务器。
