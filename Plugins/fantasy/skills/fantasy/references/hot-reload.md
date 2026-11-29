<!-- 由 Docs/05-Advanced/04-HotReload.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 热重载

热重载用的是 .NET 自带的**可回收 `AssemblyLoadContext`**，框架没有额外的热重载 API。原理是：

1. 把要热重载的代码放进一个**单独的程序集**，主程序不直接引用它。
2. 运行时把它加载到 `new AssemblyLoadContext(name, isCollectible: true)`，调用它生成的初始化类的 `Initialize()`。
3. 有新版本时，在一个新的上下文里加载并 `Initialize()`。**同名程序集的清单 Id 相同**，框架用新清单覆盖旧清单，各调度器换成新版本的处理器、事件、系统和 HTTP 控制器。
4. 对旧上下文调用 `Unload()`，自动注销它（清单已被覆盖时什么也不做）。没有引用之后，旧程序集被 GC 回收。

程序集注册、覆盖、注销的规则见 [程序集](assembly.md)。

## 1. 加载器

```csharp
using System.Runtime.Loader;
using Fantasy.Assembly;

public static class HotfixLoader
{
    private const string InitializerType = "Fantasy.Generated.MyGame_Hotfix_AssemblyInitializer";

    // 只在这里持有上下文：别处留着它或它里面 Assembly 的引用，卸载后就回收不了。
    private static AssemblyLoadContext _current;
    private static int _version;

    // 加载或重新加载热重载程序集。必须 await，不能在 Scene 线程上阻塞等待，否则进程会卡住。
    // 本身没有加锁，不要并发调用。在什么时机调用由你决定，比如一个只对内网开放的 HTTP 接口或一条 GM 消息。
    public static async Task Reload(string dllPath)
    {
        var context = new AssemblyLoadContext($"Hotfix-{++_version}", isCollectible: true);
        // 从内存加载，不锁定 dll 文件，下一次可以直接覆盖它
        var assembly = context.LoadFromStream(new MemoryStream(await File.ReadAllBytesAsync(dllPath)));
        var type = assembly.GetType(InitializerType, throwOnError: true);

        // 框架程序集来自默认上下文，可以直接转成 IAssemblyInitializer
        await ((IAssemblyInitializer)Activator.CreateInstance(type)).Initialize();

        // 新版本已经覆盖了旧清单，再卸载旧上下文：它的注销会被跳过，不影响新版本
        var old = _current;
        _current = context;
        old?.Unload();
    }

    // 卸载热重载程序集，框架自动注销它注册的全部内容
    public static void Unload()
    {
        _current?.Unload();
        _current = null;
    }
}

// 启动时先加载一次
await new MyGame_Server_AssemblyInitializer().Initialize();
await HotfixLoader.Reload(Path.Combine(AppContext.BaseDirectory, "hotfix", "MyGame.Hotfix.dll"));
Fantasy.Host.Run(args);
```

不用可回收上下文、只想临时移除一个程序集的注册时，调用生成类的 `Unregister()` 就行：`await new MyGame_Hotfix_AssemblyInitializer().Unregister();`。

## 2. 项目结构

热重载程序集这样引用框架和不重载的业务模型：

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <!-- 程序集名必须固定：覆盖靠的是由程序集名算出的 Id，改名就变成“另一个程序集”，新旧两份同时生效 -->
    <AssemblyName>MyGame.Hotfix</AssemblyName>
    <DefineConstants>$(DefineConstants);FANTASY</DefineConstants>
  </PropertyGroup>
  <ItemGroup>
    <!-- Private="false"：不把框架和 Model 复制到输出目录，运行时用主程序已经加载的那一份 -->
    <ProjectReference Include="..\Fantasy-Next.Server\Fantasy-Next.Server.csproj" Private="false" />
    <ProjectReference Include="..\Fantasy-Next.SourceGenerator\Fantasy-Next.SourceGenerator.csproj"
                      OutputItemType="Analyzer" ReferenceOutputAssembly="false"
                      SetTargetFramework="TargetFramework=netstandard2.0" />
    <ProjectReference Include="..\MyGame.Model\MyGame.Model.csproj" Private="false" />
  </ItemGroup>
</Project>
```

主程序只构建它、不引用它，再把生成的 dll 复制到一个目录供运行时加载：

```xml
<ProjectReference Include="..\MyGame.Hotfix\MyGame.Hotfix.csproj" ReferenceOutputAssembly="false" />
```

代码怎么划分：

| 放在主程序 / Model（不热重载） | 放在 Hotfix（可热重载） |
|------|------|
| `Entity` 子类（实体和组件的数据定义） | `[Message]` 消息处理器 |
| 网络协议类 | `[Event]` 事件处理器 |
| 跨版本保存状态的对象、`IAssemblyLifecycle` 的实现 | `[Entity]` 实体系统（Awake / Update / Destroy …） |
| 被热重载代码调用的接口、基类 | HTTP 控制器 |
| | `[Collectible]` 扩展点的实现（`SceneLifecycle`、`RoamingLifecycle` 等） |

> **为什么实体类型不能放进热重载程序集**：实体系统按实体的类型匹配。热重载后新程序集里的 `Player` 是一个**新的类型**，已经存在的旧 `Player` 实例匹配不上新版本的系统；同时这些实例一直引用旧程序集，旧上下文无法回收。把实体定义放在不重载的程序集里，只重载系统，就没有这个问题。

## 3. 各部分在热重载时的表现

| 内容 | 热重载后 |
|------|----------|
| `[Message]` 处理器、`[Event]` 事件处理器 | 换成新版本；卸载后移除 |
| `[Entity]` 实体系统 | 换成新版本，已登记 Update 的实体切到新的 Update 系统；重载前就存在、当时没有 Update 系统的实体不会补登记 |
| HTTP 控制器 | 跟随加载、卸载更新，卸载后对应路由返回 404 |
| `HttpLifecycle` | 只在 HTTP 服务启动时调用一次，改了要重启服务器 |
| `MongoDatabaseLifecycle` | 只在创建 Scene 时调用，不会重建数据库客户端 |
| `SceneLifecycle` | 每次调用时按当前程序集创建实例，热重载后 `OnDestroy` 执行的是新版本 |
| `RoamingLifecycle` / `TerminusLifecycle` | 先摘掉这个程序集之前注册的，再注册新版本 |
| `SceneDiscoveryLifecycle` | 旧实例先收到 `OnReplaced`（在那里停掉自己的定时器），新实例再收到一次全量通知 |
| Scene 列表 | 不受影响，Scene 固定在配置里，热重载不能增删 Scene |

## 4. 限制

- **不能热重载框架和入口程序集**：它们在默认 `AssemblyLoadContext` 里，默认上下文不能卸载。
- **Native AOT 下不能热重载**：AOT 程序不能在运行时加载新的托管程序集。
- **程序集名必须保持不变**。改了名，新旧两份注册同时存在：旧版本不会被覆盖。如果热重载程序集里有 `SceneLifecycle`、`HttpLifecycle`、`MongoDatabaseLifecycle`、`SceneDiscoveryLifecycle` 的实现，还会因为同一种 Scene 有了两个实现而抛 `InvalidOperationException: ... only one is allowed`。
- **卸载是异步的**：`Unload()` 返回时，各 Scene 还在自己的线程上处理注销，不要假设这时旧代码已经全部停止。
- **旧版本能不能被回收，取决于你的代码**。只要还有东西引用着旧程序集里的类型或委托，旧上下文就回收不了：静态字段、没移除的 `IAssemblyLifecycle`、事件订阅、没取消的定时器、仍然存活的对象（比如误放进热重载程序集的实体类型）、别处保存的 `AssemblyLoadContext` 或 `Assembly` 引用。这不影响功能，但内存不会释放。保存了热重载对象的组件也不要进对象池（`AddComponent<T>(false)`），否则会一直被池引用。框架自己已经处理了 MVC 缓存、实体工厂等引用。

`Tests/ServerHttp`（配合 `Tests/ServerHttpHotfix`）验证了完整的流程：加载 v1 → 卸载 → 加载 v2 → 不卸载直接加载 v3 覆盖 → 卸载被覆盖的 v2 不影响 v3 → 卸载 v3，以及卸载后的上下文能被 GC 真正回收。

## 相关文档

- [程序集](assembly.md)：注册、覆盖、注销，`IAssemblyLifecycle`
- [源码生成器](source-generator.md)
- [HTTP 服务](http.md)：控制器的热重载
