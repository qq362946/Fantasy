<!-- 由 Docs/00-Installation/01-Package.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 通过包管理器安装

Fantasy-Next 按运行端分成三个包，按你的项目选一个装上即可。需要调试或修改框架源码时，看 [通过源码安装](install-source.md)。

## 包一览

| 包 | 用途 | 要求 | 安装 |
|----|------|------|------|
| `Fantasy-Next.Server` | 服务器 | .NET 10 / 11（`net10.0`、`net11.0`） | NuGet |
| `Fantasy-Next.DotNet` | .NET 客户端：机器人、压测、工具 | .NET 10 / 11（`net10.0`、`net11.0`） | NuGet |
| `com.fantasy.next.unity` | Unity 客户端 | Unity 2022.3.62f1+ | OpenUPM |
| `com.fantasy.next.unity.entitas` | Unity 客户端的实体系统（可选），依赖 `com.fantasy.next.unity` | Unity 2022.3.62f1+ | OpenUPM |

> **注意**：前三个包同一个项目及其依赖链上只能引用一个。`com.fantasy.next.unity.entitas` 是 Unity 客户端的附加包，和 `com.fantasy.next.unity` 一起装。

## 服务器与 .NET 客户端

两个包都发布在 [nuget.org](https://www.nuget.org/)，服务器项目装 `Fantasy-Next.Server`，客户端项目装 `Fantasy-Next.DotNet`。任选一种方式：

### 方式一：Rider

1. 在 **Solution Explorer** 中右键要安装的项目，选择 **Manage NuGet Packages**。
2. 在 NuGet 窗口的搜索框输入 `Fantasy-Next.Server`（客户端输入 `Fantasy-Next.DotNet`）。
3. 选中搜索结果，在右侧选择版本（默认最新版）。
4. 点击项目名旁边的 **+** 按钮安装，在手动编译一下工程或解决方案。

### 方式二：Visual Studio

1. 在 **解决方案资源管理器** 中右键要安装的项目，选择 **管理 NuGet 程序包**。
2. 切换到 **浏览** 选项卡，搜索 `Fantasy-Next.Server`（客户端搜索 `Fantasy-Next.DotNet`）。
3. 选中搜索结果，在右侧选择版本，点击 **安装**，再手动编译一下工程或解决方案。

### 方式三：VS Code

需要安装 **C# Dev Kit** 扩展。

1. 按 `Ctrl+Shift+P`（macOS 为 `Cmd+Shift+P`），输入并选择 **NuGet: Add NuGet Package...**。
2. 输入 `Fantasy-Next.Server`（客户端输入 `Fantasy-Next.DotNet`），回车搜索。
3. 选中包，再选择版本，按提示选择要安装到的项目，再手动编译一下工程或解决方案。

### 方式四：命令行

在项目目录下执行：

```bash
dotnet add package Fantasy-Next.Server    # 服务器项目
dotnet add package Fantasy-Next.DotNet    # 客户端项目
```

### 安装后

项目需要开启 `<ImplicitUsings>enable</ImplicitUsings>`，生成的代码依赖隐式 using。业务拆成多个项目（入口 → Hotfix → Entity）时，只在最底层项目安装一次，上层通过项目引用间接获得。

包会自动完成以下配置，不需要改 csproj：

- 定义 `FANTASY` 编译符号，并把源码生成器带给直接和间接引用的项目。
- 再手动编译一下工程或解决方案，包会创建 `Fantasy.jsonc` 并同步 `Fantasy.schema.json`。已有的 `Fantasy.jsonc` 会保留，并随构建和发布复制到输出目录。

如果要在编译前编辑配置，安装并还原包后，在服务器入口项目目录执行 `dotnet msbuild -t:FantasyInitConfig` 即可生成这两个文件。多目标项目请指定其中一个框架，例如追加 `-p:TargetFramework=net11.0`。

## Unity 客户端

Unity 包通过 [OpenUPM](https://openupm.com/packages/com.fantasy.next.unity/) 发布。OpenUPM 是 Unity Package Manager 的第三方注册表，添加一次注册表后，就能在 Package Manager 里安装和更新。

### 方式一：Package Manager 界面（推荐）

1. **添加 OpenUPM 注册表**

   在菜单栏选择 **Edit → Project Settings**，左侧选择 **Package Manager**，在 **Scoped Registries** 区域点击 **+**，填写：

   | 字段 | 值 |
   |------|-----|
   | Name | `package.openupm.com` |
   | URL | `https://package.openupm.com` |
   | Scope(s) | `com.fantasy.next.unity` |

   点击 **Save**（或 **Apply**）保存。

2. **安装包**

   打开 **Window → Package Manager**，点击左上角的 **+**，选择 **Add package by name...**：

   - **Name** 填 `com.fantasy.next.unity`
   - **Version** 填版本号（例如 `1.0.0`），留空则安装最新版

   点击 **Add**。

3. **等待导入完成**

   Unity 会自动下载并导入包及其依赖 `com.unity.nuget.newtonsoft-json`。完成后 Package Manager 里出现 **Fantasy Next**，菜单栏出现 **Fantasy → 程序集注册**。

### 方式二：编辑 manifest.json

在 Unity 项目的 `Packages/manifest.json` 中加入注册表和依赖，回到 Unity 会自动导入：

```json
{
  "scopedRegistries": [
    {
      "name": "package.openupm.com",
      "url": "https://package.openupm.com",
      "scopes": ["com.fantasy.next.unity"]
    }
  ]
}
```

已有 `scopedRegistries` 或 `dependencies` 时，只追加对应条目，不要覆盖原有内容。

### 安装后：注册程序集

1. 在需要使用 Fantasy 的程序集的 **Assembly Definition References** 里加上 `Fantasy-Next.Unity`。
2. 打开 **Fantasy → 程序集注册**，打开该程序集的开关。窗口会写入 `csc.rsp`（`-define:FANTASY`）、`Assets/Fantasy/Resources/FantasySettings.asset` 和防 IL2CPP 裁剪的 `Assets/Fantasy/link.xml`，这三个文件都要提交到版本库。

### 可选：实体系统

想在 Unity 里用和服务器同一套实体、组件、系统的写法时，再装 `com.fantasy.next.unity.entitas`：在 Package Manager 里 **Add package by name...** 填这个名字即可，上面添加的注册表对它同样有效。它和网络无关，不需要服务器。安装后的设置和用法见 [Unity 客户端的实体系统](unity-entity.md)。

## 升级

- NuGet：在 Rider / Visual Studio 的 NuGet 窗口里对 Fantasy-Next 包点击升级（Visual Studio 在 **更新** 选项卡），或执行 `dotnet add package <包名>` 取最新版。`Fantasy.schema.json` 自动更新；`Fantasy.jsonc` 不会被覆盖，新增配置项对照 [配置文档](configuration.md) 手动补上。
- Unity：在 Package Manager 左侧切到 **My Registries**，选中 **Fantasy Next**，点击 **Update**；或直接修改 `manifest.json` 里的版本号。

## 让 AI 帮你安装

在项目根目录把下面这段发给 AI 编程助手，它会读本文并照着完成安装：

```text
阅读 Fantasy-Next 包管理器安装文档 https://github.com/qq362946/Fantasy/blob/main/Docs/00-Installation/01-Package.md，按文档为当前项目安装或升级 Fantasy-Next：
1. 先检查：这是 .NET 项目还是 Unity 项目，SDK 或 Unity 版本是否满足文档要求，是否已经装过 Fantasy-Next。
2. 没装过就按文档安装（.NET 用命令行方式，Unity 用编辑 manifest.json 方式）；装过就升级到最新版。
3. 要装到哪个项目等需要我决定的事，先问我。不要新建项目，不要覆盖已有的 Fantasy.jsonc。
4. 完成后构建验证，告诉我改了哪些文件，以及还有哪些步骤要我在 IDE 或 Unity 里手动完成。
```

## 下一步

- [启动服务器](startup-server.md)：用默认配置把服务器跑起来，并理解配置为什么这样写。
- [启动 .NET 客户端](startup-dotnet-client.md) / [启动 Unity 客户端](startup-unity.md)：连上服务器。
