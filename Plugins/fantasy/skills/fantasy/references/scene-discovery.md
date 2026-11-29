<!-- 由 Docs/05-Advanced/01-SceneDiscovery.md 生成，不要手改：改文档后运行 Plugins/fantasy/scripts/sync-references.py -->

# 服务发现

[服务器间通信](inner-messaging.md)只需要一个 peerId，真正的内网地址由框架查一张表得到，这张表就是 **Scene 目录（`SceneDirectory`）**。目录里的数据从哪来，由**服务发现**决定：

| 模式 | 打开方式 | 目录内容 | 运行中会变吗 |
|------|----------|----------|-------------|
| 只用配置表（默认） | 不写 `discovery`，或 `provider` 为空 | 启动时放入 `Fantasy.jsonc` 里的**全部** Scene | 不会 |
| 接入注册中心 | `discovery.provider` 或命令行 `--discovery` 指定一个注册过的实现 | 注册中心推来的：哪些 Scene 在线、在哪个地址 | 会：上线、下线、重启、换地址都会同步 |

**刚开始用框架可以不管这一篇**，默认的配置表模式就够了。两种模式下业务代码写法完全一样，部署时再打开就行。

接入注册中心能解决的问题：

- **地址不用写死**：各进程启动时把自己的地址注册上去，其他进程自动发现。`innerBindIP` 可以写 `0.0.0.0`，配合 `advertiseIP`。
- **知道谁真的在线**：配置表模式下，目录里有某个 Scene 只代表“配置里有它”，不代表它已经启动；注册中心里的记录才代表正在服务。
- **能感知重启和迁移**：同一个 SceneId 换了实例时，框架会断开连向旧实例的连接，下一条消息按新地址重连。
- **SceneId 不会被两个实例同时占用**：注册是原子的占用，被占用时启动失败；运行中被别人占走时整个进程退出。

> **注意**：Scene 列表仍然固定在配置里。服务发现只负责“配置里的 Scene 现在在哪、是否在线”，**不能在运行中的进程里新增 Scene**，也不会分配 SceneId。要扩容，就在 `Fantasy.jsonc` 里加上新的 Process / Scene，再启动那个进程，其他进程会通过服务发现自动看到它。

所有类型都在命名空间 `Fantasy.Discovery`。

## 1. 配置与注册

```jsonc
"discovery": {
  // 用 Host.AddSceneDiscovery 注册的名字，不区分大小写；为空时只用配置表。命令行 --discovery（-d）优先。
  "provider": "consul",
  // 写进注册记录的内网 IP，其他进程用它连接本进程的 Scene。为空时用机器的 innerBindIP。
  // innerBindIP 是 0.0.0.0 或 :: 时必须填，否则 Scene 创建时报错 "... set discovery.advertiseIP."。
  // 填了但不是合法 IP，加载配置就失败。外网地址始终用 outerIP，不受它影响。
  "advertiseIP": "10.0.0.5",
  // 原样交给实现，键由实现决定（注册中心地址、前缀、令牌等）。值同样支持 ${环境变量}，适合放令牌。
  "options": { "address": "http://${CONSUL_HOST}:8500" }
}
```

```csharp
await new MyGame_Server_AssemblyInitializer().Initialize();

// 必须在 Host.Run 之前调用（Host.Run 会一直阻塞到关闭）。可以注册多个，用配置或 --discovery 选其中一个，没选中的工厂不会被调用。
// 名字重复抛 InvalidOperationException；名字为空白抛 ArgumentException；工厂为 null 抛 ArgumentNullException。
// 工厂收到的是合并了命令行之后的 DiscoveryConfig，返回 null 时启动失败。注册是显式调用，不靠反射，Native AOT 下也能用。
Host.AddSceneDiscovery("shared-folder", config => new SharedFolderSceneDiscovery(config));

Host.Run(args);
```

```bash
dotnet MyGame.Server.dll -m Release -p 1 --discovery shared-folder   # 不改配置文件，用命令行切换
```

启动日志里的 `Discovery ...` 一行显示实际生效的服务发现，`config only` 表示没打开。名字没注册时启动报 `Scene discovery 'xxx' is not registered; call Host.AddSceneDiscovery before Host.Run.`。代码里用 `Config.Discovery` 读取配置，`Enabled` 表示是否打开。

## 2. 查找 Scene：SceneDirectory

`SceneDirectory` 是静态类，任意线程都能调用：

```csharp
// 按类型查找，会跳过暂时不可达的 Scene，适合挑一个目标发消息。还有不带 worldId 的重载
var maps = SceneDirectory.GetBySceneType(scene.SceneConfig.WorldConfigId, "Map");
if (maps.Count == 0) return;
var mapPeerId = maps[Random.Shared.Next(maps.Count)].PeerId;

try
{
    await scene.PeerMessenger.Send(mapPeerId, G2M_TestEmptyMessage.Create());
}
catch (PeerDisconnectedException)
{
    // 目标刚好下线：它会被标记为不可达，下次 GetBySceneType 会跳过它。
    // 不要把 PeerId 当成“对方一定在线”，发消息时总要处理这个异常。
}

SceneDirectory.TryGet(sceneId, out var endpoint);  // 按 SceneId 查找
SceneDirectory.Get(sceneId);                       // 找不到抛 KeyNotFoundException：没配置、还没发现、或已下线
SceneDirectory.GetAll();                           // 全部记录。TryGet / Get / GetAll 都不跳过不可达的
SceneDirectory.IsUnreachable(sceneId);             // 是否 5 秒内连接失败过
```

**不可达标记**：挂掉的 Scene 要等注册中心的记录过期才会从目录删掉，这期间每条消息都去重连一次代价很高。所以连接某个 Scene 失败后，框架把它标记为不可达 **5 秒**，期间发给它的消息不再尝试连接，直接以 `PeerDisconnectedException` 失败；5 秒后再试一次，连上就恢复；如果目录里它换了实例（地址或 `Epoch` 变了），**立即**恢复。发给同进程 Scene 的消息不经过目录，不受这个标记影响。

目录里的每条记录是一个 `SceneEndpoint`：`SceneId`（1 ~ 65535）、`ProcessId`、`WorldId`、`SceneType`、`InnerAddress`（`ip:port`，IPv6 写成 `[ip]:port`，不能为空）、`OuterProtocol` / `OuterAddress`（不对外时为空）、`Epoch`（实例代号，同一 SceneId 换了实例时不同，配置表模式下为 0）、`Metadata`（附加信息，框架不解析），以及由 `ProcessId` 和 `SceneId` 算出来的 `PeerId`。本进程注册的记录由框架生成：`InnerAddress` 是 `advertiseIP`（或 `innerBindIP`）加 `innerPort`，`Epoch` 是本次启动的时间戳。

## 3. 上线与下线通知：SceneDiscoveryLifecycle

```csharp
// [Collectible("Gate")] 只用于 Gate，不写参数用于所有 Scene，多种用逗号分隔。
// 每种 Scene 只能有一个，多于一个时启动失败（Scene 'X' has 2 SceneDiscoveryLifecycle classes ...），
// 不带参数的 [Collectible] 也算进每种 Scene。没有提供时什么也不做。
[Collectible("Gate")]
public sealed class GateDiscoveryLifecycle : SceneDiscoveryLifecycle
{
    // 每个本地 Scene 一个实例，字段可以保存这个 Scene 自己的状态
    private readonly HashSet<uint> _maps = new();

    // 一个 Scene 出现在目录里。scene 是收到通知的本地 Scene，endpoint 是上线的 Scene，用 endpoint.PeerId 给它发消息。
    // 启动时会先对目录里已有的每个 Scene（包括自己）各补发一次，不管各进程的启动顺序如何，都能知道全部 Scene。
    protected override async FTask OnSceneAdded(Scene scene, SceneEndpoint endpoint)
    {
        if (endpoint.SceneType == "Map") _maps.Add(endpoint.SceneId);
        await FTask.CompletedTask;
    }

    // 一个 Scene 从目录里消失。调用前连向它的连接已经断开，进行中的调用已经失败。在这里清理和它相关的状态。
    // 同一个 SceneId 换了实例（地址或 Epoch 变了）时，先 OnSceneRemoved 旧记录，再 OnSceneAdded 新记录。
    protected override async FTask OnSceneRemoved(Scene scene, SceneEndpoint endpoint)
    {
        _maps.Remove(endpoint.SceneId);
        await FTask.CompletedTask;
    }

    // 这个实例不再使用：热重载换成了新实例（新实例会再收到一次全量补发），或者程序集被卸载。在这里停掉自己启动的定时器。
    protected override async FTask OnReplaced(Scene scene) => await FTask.CompletedTask;

    // 都在 Scene 自己的线程上调用，框架不等待它们完成，只做轻量工作；抛异常只记日志。Scene 关闭开始后不再调用，OnReplaced 也不调用。
}
```

> **注意：两种模式下“上线”的含义不同。**配置表模式下，目录从启动起就是配置里的全部 Scene，所以每个 Scene 启动时会对配置里的每个 Scene 收到一次 `OnSceneAdded`，**即使对方进程还没启动**，之后也不会有 `OnSceneRemoved`。只有接入注册中心后，这两个回调才对应真实的上线和下线。

## 4. 实现 ISceneDiscovery

接入某个注册中心，就是实现 `ISceneDiscovery`：把注册中心里的数据转成 `SceneEndpoint` 推给框架，同时负责把本进程的 Scene 注册上去、注销下来。

```csharp
public interface ISceneDiscovery : IAsyncDisposable
{
    Task StartAsync(ISceneDirectorySink directory, CancellationToken cancellationToken);
    Task RegisterAsync(SceneEndpoint endpoint, CancellationToken cancellationToken);
    Task DeregisterAsync(SceneEndpoint endpoint, CancellationToken cancellationToken);
}

// 框架给你的推送接口，任意线程都能调用
public interface ISceneDirectorySink
{
    void Reset(IEnumerable<SceneEndpoint> endpoints);   // 用全量替换目录，框架算出增删改
    void Upsert(SceneEndpoint endpoint);                // 增加或更新一个
    void Remove(uint sceneId);                          // 删除一个，不存在时什么也不做
    void Lost(SceneEndpoint endpoint, string reason);   // 本进程注册的 Scene 被别的实例占走了，整个进程失败退出
}
```

框架的调用顺序：

1. **启动服务发现**：用名字找到工厂并创建实例，调用 `StartAsync`，**等它返回**。
2. **创建 Scene**：`OnCreate` 完成、开始监听后，Scene 立即加入本进程的目录。同进程的其他 Scene 马上能找到它，注册中心推来的旧数据也不会把它删掉或改掉。
3. **注册**：本进程全部 Scene 都开始监听后，逐个调用 `RegisterAsync`。
4. **运行**：注册中心的变化通过 `sink` 推进来。
5. **关闭**：先逐个 `DeregisterAsync`，让其他进程先收到下线通知、不再发新消息；然后关闭 Scene（`OnDestroy` 在这时执行）；最后 `DisposeAsync`。

实现必须遵守的约定，写在下面这个示例的注释里。它把每个 Scene 写成共享目录（比如 NFS）里的一个 JSON 文件，定时轮询全量，只依赖 BCL：

```csharp
using System.Collections.Concurrent;
using System.Text.Json;
using Fantasy;
using Fantasy.Discovery;

// 教学用：每个 Scene 一个文件 {folder}/{SceneId}.json。discovery.options：folder（必填）、interval（轮询毫秒，默认 1000）。
public sealed class SharedFolderSceneDiscovery : ISceneDiscovery
{
    private readonly string _folder;
    private readonly int _interval;
    private readonly ConcurrentDictionary<uint, SceneEndpoint> _registered = new(); // 本进程注册的，用来发现“被别人占走”
    private readonly CancellationTokenSource _stop = new();
    private ISceneDirectorySink _sink;
    private Task _poll = Task.CompletedTask;

    public SharedFolderSceneDiscovery(DiscoveryConfig config)
    {
        // 在工厂里校验 options：配置错误在启动时就失败，比运行中才出错好排查
        if (!config.Options.TryGetValue("folder", out var folder) || string.IsNullOrWhiteSpace(folder))
        {
            throw new ArgumentException("discovery.options.folder is required.");
        }
        _folder = folder;
        _interval = config.Options.TryGetValue("interval", out var interval) ? int.Parse(interval) : 1000;
        Directory.CreateDirectory(_folder);
    }

    public Task StartAsync(ISceneDirectorySink directory, CancellationToken cancellationToken)
    {
        _sink = directory;
        // 约定：返回前第一次全量 Reset 必须完成。框架等它返回后才创建 Scene，否则 Scene 一启动就发的消息找不到目标。
        // 监听断线重连后，也应该再 Reset 一次全量，由框架计算差异。
        directory.Reset(ReadAll());
        _poll = PollAsync(_stop.Token);
        return Task.CompletedTask;
    }

    public async Task RegisterAsync(SceneEndpoint endpoint, CancellationToken cancellationToken)
    {
        var path = PathOf(endpoint.SceneId);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(endpoint), cancellationToken);

        try
        {
            // 先写临时文件再 Move：别人读不到写了一半的文件；目标已存在时 Move 失败，相当于原子“占用”。
            File.Move(temp, path, overwrite: false);
        }
        catch (IOException)
        {
            File.Delete(temp);
            // 约定：同一个 SceneId 已被 Epoch 不同的实例占用时必须抛异常，不能覆盖，否则消息会发到错误的实例。
            throw new InvalidOperationException($"Scene {endpoint.SceneId} is already registered; file {path}.");
        }

        // 续租、心跳由实现自己负责（这个示例没有，见示例后面的说明）
        _registered[endpoint.SceneId] = endpoint;
    }

    public Task DeregisterAsync(SceneEndpoint endpoint, CancellationToken cancellationToken)
    {
        _registered.TryRemove(endpoint.SceneId, out _);
        var path = PathOf(endpoint.SceneId);

        // 约定：只删除 Epoch 相同的记录，不能删掉别的实例。
        // 注销后框架只是把记录取消固定，它仍然留在目录里，要等实现把删除推回来（Remove 或不含它的 Reset）才会删掉，
        // 所以注销之后注册中心要把删除推送回来，否则本进程的其他 Scene 收不到 OnSceneRemoved。这个示例靠下一轮轮询推回。
        if (Read(path)?.Epoch == endpoint.Epoch) File.Delete(path);
        return Task.CompletedTask;
    }

    // 停止监听和续租、释放连接，在 Scene 全部关闭之后调用
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try { await _poll; } catch (OperationCanceledException) { }
        _stop.Dispose();
    }

    private async Task PollAsync(CancellationToken token)
    {
        while (true)
        {
            await Task.Delay(_interval, token);
            try
            {
                var all = ReadAll();
                _sink.Reset(all); // 全量交给框架，由它计算差异

                foreach (var mine in _registered.Values)
                {
                    var current = all.FirstOrDefault(endpoint => endpoint.SceneId == mine.SceneId);
                    if (current != null && current.Epoch != mine.Epoch)
                    {
                        // 被别的实例占走了（比如和注册中心断开太久、记录过期后被别人注册）。
                        // 框架记错误日志，让 Host.Run 以 InvalidOperationException 结束，保证一个 SceneId 只有一个实例对外服务。
                        _sink.Lost(mine, $"file {PathOf(mine.SceneId)} now holds epoch {current.Epoch}");
                    }
                }
            }
            catch (Exception e)
            {
                Log.Error($"SharedFolderSceneDiscovery poll failed: {e}"); // 一次失败不能停掉轮询，下一轮重试
            }
        }
    }

    private List<SceneEndpoint> ReadAll()
    {
        var result = new List<SceneEndpoint>();
        foreach (var file in Directory.EnumerateFiles(_folder, "*.json"))
        {
            var endpoint = Read(file);
            // 过滤脏数据：Reset / Upsert 会校验每条记录，SceneId 不在 1 ~ 65535 或 InnerAddress 为空时直接抛异常，
            // 注册中心里可能有别人写的数据，进入目录前要自己先过滤，不能让一条脏数据让整个同步失败。
            if (endpoint == null || Path.GetFileNameWithoutExtension(file) != endpoint.SceneId.ToString() ||
                endpoint.SceneId is 0 or > ushort.MaxValue || string.IsNullOrEmpty(endpoint.InnerAddress))
            {
                continue;
            }
            result.Add(endpoint);
        }
        return result;
    }

    private static SceneEndpoint Read(string path)
    {
        try { return JsonSerializer.Deserialize<SceneEndpoint>(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }

    private string PathOf(uint sceneId) => Path.Combine(_folder, $"{sceneId}.json");
}
```

这个示例**缺了生产环境必需的租约**：进程被 `kill -9` 或机器断电时，`DeregisterAsync` 不会执行，文件会一直留着，别人永远看不到它下线，它重启时还会因为“已被占用”而启动失败。另外 `JsonSerializer` 的反射序列化在 Native AOT 下要换成源码生成的 `JsonSerializerContext`。

## 相关文档

- [服务器间通信（PeerMessenger）](inner-messaging.md)
- [Fantasy.jsonc 配置详解](configuration.md)
- [命令行参数与部署](command-line.md)
- [程序集](assembly.md)：`[Collectible]`；[热重载](hot-reload.md)
