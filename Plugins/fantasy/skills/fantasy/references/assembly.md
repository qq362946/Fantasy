<!-- 由 Docs/05-Advanced/02-Assembly.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 程序集

框架运行时**不做反射扫描**。消息处理器、事件、实体系统、网络协议、`SceneLifecycle` 这些要被框架发现的类型，都由[源码生成器](source-generator.md)在编译期找出来，为每个程序集生成一个初始化类。启动时调用它的 `Initialize()`，把这个程序集登记成一份**程序集清单（`AssemblyManifest`）**交给框架，框架里的各个调度器收到通知后，把清单里的内容合并到自己的表里。

因为是按程序集登记的，一个程序集可以注册、注销，也可以用新版本覆盖，这就是[热重载](hot-reload.md)的基础。

## 1. 初始化程序集

```csharp
using Fantasy.Generated; // 生成的初始化类都在这个命名空间

// 每个程序集都要调用一次自己的初始化类，漏掉的程序集里的处理器、事件、实体类型都不会生效。
// 类名是程序集名（- 和 . 换成 _）加 _AssemblyInitializer，规则见“启动服务器”一文。
await new MyGame_Model_AssemblyInitializer().Initialize();
await new MyGame_Logic_AssemblyInitializer().Initialize();

// 框架自己的程序集在 Host.Run 里初始化，不用管。
Fantasy.Host.Run(args);
```

初始化类的行为：

- **`Initialize()`**：同一个程序集只执行一次，重复调用直接返回。它把注册器交给框架，并等所有调度器处理完才返回。返回的是 `Task`，必须 `await`。**不要在 Scene 线程上用 `.Wait()` / `.GetResult()` 阻塞等待**：调度器要回到 Scene 自己的线程上处理，线程被阻塞就永远等不到，进程会卡住。
- **`Unregister()`**：从框架注销这个程序集，任意新建的实例都能调用。清单已经注销、或已被同名新版本替换时什么也不做。注销后可以再次 `Initialize()`。
- **`AssemblyManifestId`**：由程序集名计算的 64 位哈希，**同名程序集的 Id 相同**，热重载时新版本就是靠这一点覆盖旧版本。
- **卸载钩子**：程序集加载在非默认的 `AssemblyLoadContext` 里时，`Initialize()` 会订阅它的卸载事件，卸载时自动注销。

> **注意**：`Initialize()` 是先置位“已初始化”标记、先把清单存进框架，再等各调度器处理。所以只要有一个调度器抛异常，`Initialize()` 虽然失败了，清单却已经是注册状态，再调用一次会直接返回。要重试，先 `await initializer.Unregister()`（它会复位标记），修好问题后再 `Initialize()`。

先注册程序集、后创建 Scene 是可以的：调度器登记时，会对已经注册的所有清单补发一次通知。

## 2. [Collectible]：按基类收集类型

需要“找出所有实现了某接口的类”时，不要用反射扫描，给这些类标 `[Collectible]`（命名空间 `Fantasy.Assembly`），运行时按基类或接口从清单里取出来。框架自己的扩展点就是这样发现的：`SceneLifecycle`、`HttpLifecycle`、`MongoDatabaseLifecycle`、`RoamingLifecycle`、`TerminusLifecycle`、`SceneDiscoveryLifecycle`。

```csharp
[Collectible]               // 不区分 Scene
[Collectible("Gate")]       // 只用于 Gate
[Collectible("Gate, Map")]  // 多种 Scene，逗号分隔，空格可有可无

// 从一个程序集清单里取（通常在下一节的 IAssemblyLifecycle.OnLoad 里拿到 manifest）：
manifest.GetCollectedTypes<IGmCommand>();          // 本程序集里所有标了 [Collectible]、继承或实现 IGmCommand 的类型，不管标了哪个 Scene
manifest.CreateCollected<IGmCommand>();            // 为上面每个类型创建一个新实例
manifest.GetCollectedTypes<IGmCommand>("Gate");    // 不区分 Scene 的类 + 标了 Gate 的类；scene 为 null 时只有不区分 Scene 的类
manifest.CreateCollected<IGmCommand>("Gate");
```

哪些类会被收集：

| 情况 | 结果 |
|------|------|
| 非抽象、非泛型、`public` / `internal` 的类 | ✅ 收集。按每一层基类和接口（包括间接继承的）都能查到 |
| 抽象类、泛型类 | ❌ 不收集，但可以作为查询用的基类 |
| 嵌套在 `private` 类或泛型类里的类 | ❌ 不收集，生成的代码访问不到 |
| 没标 `[Collectible]` 的子类 | ❌ 不收集，特性不继承 |
| 用 `System.*` 下的类型（`object`、`IDisposable` …）作为基类查询 | ❌ 不建索引，查不到 |
| 没有可访问的无参构造函数 | `GetCollectedTypes` 能取到；`CreateCollected` 抛 `InvalidOperationException`，信息里带类型名 |

## 3. 跟随程序集加载和卸载：IAssemblyLifecycle

想让自己的组件也跟着程序集的注册、覆盖、注销自动更新（比如一个插件式的 GM 命令表），就实现 `IAssemblyLifecycle`，写法和框架里的 `EventScheduler`、`MessageDispatcher` 一样：

```csharp
using Fantasy;
using Fantasy.Assembly;
using Fantasy.Entitas;

// GM 命令：实现类标 [Collectible]（可以指定 Scene）就会被收集
public interface IGmCommand
{
    string Name { get; }
    string Execute(Scene scene, string[] args);
}

// 挂在 Scene 上的命令表，跟随程序集的加载和卸载更新
public sealed class GmCommandComponent : Entity, IAssemblyLifecycle
{
    // 按程序集分组保存：卸载或覆盖某个程序集时，只动它自己的命令
    private readonly Dictionary<long, Dictionary<string, IGmCommand>> _byManifest = new();

    // 程序集注册，或同名程序集重新注册（覆盖）时调用。
    // 覆盖时只有 OnLoad，不会先发 OnUnload，所以要能处理“同一个 Id 第二次到来”：这里直接替换。
    // 抛异常会让 Initialize() / Add() 失败。多个 IAssemblyLifecycle 是并发调用的，不要依赖它们的先后顺序。
    public Task OnLoad(AssemblyManifest manifest)
    {
        // OnLoad / OnUnload 由触发注册的线程调用，不一定是 Scene 线程。
        // RunOnContext 把操作投递到 Scene 线程执行并等它完成，异常会传回来；上下文已关闭时抛 ObjectDisposedException。
        return AssemblyLifecycle.RunOnContext(Scene.Context, () =>
        {
            var commands = new Dictionary<string, IGmCommand>();
            foreach (var command in manifest.CreateCollected<IGmCommand>(Scene.SceneType))
            {
                commands[command.Name] = command;
            }
            _byManifest[manifest.AssemblyManifestId] = commands;
        });
    }

    // 程序集注销或卸载时调用。这里抛异常只记日志，不会中断注销。
    public Task OnUnload(AssemblyManifest manifest)
    {
        return AssemblyLifecycle.RunOnContext(Scene.Context, () => _byManifest.Remove(manifest.AssemblyManifestId));
    }

    public string Execute(string name, string[] args)
    {
        foreach (var commands in _byManifest.Values)
        {
            if (commands.TryGetValue(name, out var command)) return command.Execute(Scene, args);
        }
        return $"unknown command: {name}";
    }
}

[Collectible]
public sealed class GameSceneLifecycle : SceneLifecycle
{
    protected override async FTask OnCreate(Scene scene)
    {
        // 传 false 不进对象池：它保存着热重载程序集里的实例，回到池里会一直引用旧程序集，旧版本就回收不了。
        var gm = scene.AddComponent<GmCommandComponent>(false);
        // Add 会对已经注册的每个程序集补发一次 OnLoad，都完成后才返回。
        // 框架没有“列出所有已注册清单”的公开 API，要遍历所有程序集就用这个办法。
        await AssemblyLifecycle.Add(gm);
    }

    protected override async FTask OnDestroy(Scene scene)
    {
        // 不再需要时一定要 Remove，否则它一直被静态集合引用，Scene 关闭后还会收到通知。
        var gm = scene.GetComponent<GmCommandComponent>();
        if (gm != null) AssemblyLifecycle.Remove(gm);
        await FTask.CompletedTask;
    }
}

// 命令写在任何经过源码生成的程序集里都行，包括热重载程序集
[Collectible("Map")]
public sealed class OnlineCountCommand : IGmCommand
{
    public string Name => "online";
    public string Execute(Scene scene, string[] args) => $"scene {scene.SceneConfigId} ok";
}
```

`GmCommandComponent` 和 `IGmCommand` 要放在**不会被热重载**的程序集里，只有命令的实现放进热重载程序集，原因见 [热重载 · 项目结构](hot-reload.md#2-项目结构)。

`AssemblyManifest` 上的其他成员：`AssemblyName`、`Assembly`，以及 `GetSourceGenerator<T>(name)`（按名字取生成的注册器，找不到时抛 `KeyNotFoundException`）。注册器不一定存在，比如实体系统、`[Collectible]` 的注册器只在程序集里有相应内容时才生成，客户端则根本没有，所以收集类型时优先用 `GetCollectedTypes` / `CreateCollected`。`AssemblyLifecycle.Dispose()` 会清空所有已登记的回调，之后所有调度器都收不到通知，业务代码不要用。

## 4. 客户端

- **.NET 客户端**：和服务器一样手动调用初始化类，见 [启动 .NET 客户端](startup-dotnet-client.md)。
- **Unity 客户端**：在菜单 **Fantasy → 程序集注册** 里勾选程序集，`Client.Start()` 时自动初始化，不用手动调用。勾选的程序集是并发初始化的，结果汇总在 `Client.Initialized` 里，`Session.Connect` 会先等它完成；初始化抛的异常也由 `Session.Connect` 抛出。见 [启动 Unity 客户端](startup-unity.md)。

客户端只有网络相关的部分：`AssemblyManifest`、`AssemblyLifecycle`、`IAssemblyLifecycle`，以及协议、消息处理器的注册器。没有 `[Collectible]`、事件和实体系统。

## 相关文档

- [源码生成器](source-generator.md)：生成条件、生成了什么、编译期报错
- [热重载](hot-reload.md)
- [启动服务器 · 初始化类的名字](startup-server.md#初始化类的名字)
