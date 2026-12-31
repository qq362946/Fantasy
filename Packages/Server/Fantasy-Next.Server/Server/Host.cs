using System.Net;
using Fantasy.Commands;
using Fantasy.Discovery;
using Fantasy.Generated;
using Fantasy.Helper;

namespace Fantasy;

public static class Host
{
    /// <summary>
    /// Fantasy版本
    /// </summary>
    public const string VERSION = "Fantasy Next 1.0.7";
    
    /// <summary>
    /// Host 的Task
    /// </summary>
    private static TaskCompletionSource _taskCompletionSource;

    /// <summary>
    /// 命令行参数
    /// </summary>
    public static CommandLineOptions CommandLineOptions { get; internal set; }
    
    /// <summary>
    /// 当前 Host 下运行的Process
    /// </summary>
    private static readonly List<Process> Processes = new List<Process>();

    /// <summary>
    /// 用 AddSceneDiscovery 注册的服务发现实现
    /// </summary>
    private static readonly Dictionary<string, Func<DiscoveryConfig, ISceneDiscovery>> DiscoveryFactories = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 这次启动使用的服务发现，只用配置表时是 StaticSceneDiscovery
    /// </summary>
    private static ISceneDiscovery _discovery;

    /// <summary>
    /// 已经注册到服务发现的本地 Scene，关闭时逐个注销
    /// </summary>
    private static readonly List<SceneEndpoint> RegisteredScenes = new();

    /// <summary>
    /// 本地 Scene 在服务发现里的记录，Scene 创建时生成，注册时使用。只在 Host 的线程上读写。
    /// </summary>
    private static readonly Dictionary<uint, SceneEndpoint> LocalEndpoints = new();

    /// <summary>
    /// 这次启动的实例代号，同一个 SceneId 的不同实例靠它区分；为 0 表示没有打开服务发现。
    /// </summary>
    private static long _epoch;

    /// <summary>
    /// 注册一个服务发现实现。配置文件的 discovery.provider 或启动参数 --discovery 用 name 选中它。
    /// 必须在 Run 之前调用。
    /// </summary>
    public static void AddSceneDiscovery(string name, Func<DiscoveryConfig, ISceneDiscovery> factory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(factory);

        if (!DiscoveryFactories.TryAdd(name, factory))
        {
            throw new InvalidOperationException($"Scene discovery '{name}' is already registered.");
        }
    }

    // 启动时打印一次：版本、运行环境、这次启动的是什么、配置的规模和生效的限制。一条日志，六行，对齐。
    private static void LogFantasyVersion()
    {
        var runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;
        var platform = System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier;
        var compilation = System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeCompiled ? "JIT" : "Native AOT";
        var gc = System.Runtime.GCSettings.IsServerGC ? "Server GC" : "Workstation GC";
        // Develop 模式启动配置里的全部进程，ProcessId 不起作用；其他模式只启动指定的那一个。
        var process = string.Equals(CommandLineOptions.RuntimeMode, "Develop", StringComparison.OrdinalIgnoreCase)
            ? "all processes"
            : $"process {CommandLineOptions.ProcessId}";
        var server = Config.Server;

        Log.Info(string.Join(Environment.NewLine,
            VERSION,
            $"  Runtime   {runtime} | {platform} | {compilation} | {gc}",
            $"  Startup   {CommandLineOptions.RuntimeMode} | {process} | type {CommandLineOptions.ProcessType} | group {CommandLineOptions.StartupGroup}",
            $"  Topology  {Count(server.GetMachines().Count, "machine")} | {Count(server.GetWorlds().Count, "world")} | {Count(server.GetProcesses().Count, "process", "processes")} | {Count(server.GetScenes().Count, "scene")}",
            $"  Discovery {(Config.Discovery.Enabled ? Config.Discovery.Provider : "config only")}",
            $"  Limits    message {Size(Config.Network.MaxMessageSize)} | session idle {Duration(Config.Session.IdleTimeout)}, checked every {Duration(Config.Session.IdleInterval)}"));

        static string Count(int count, string singular, string plural = null) => $"{count} {(count == 1 ? singular : plural ?? singular + "s")}";

        // 给人看的大小，保留一位小数。默认的 1048560 字节差 16 字节不到 1 MB，按四舍五入后的结果选单位，显示成 1 MB 而不是 1024 KB。
        static string Size(long bytes) => bytes >= 0.95 * 1024 * 1024 ? $"{bytes / (1024d * 1024):0.#} MB" : bytes >= 0.95 * 1024 ? $"{bytes / 1024d:0.#} KB" : $"{bytes} B";

        static string Duration(long milliseconds) => milliseconds >= 1000 && milliseconds % 1000 == 0 ? $"{milliseconds / 1000} s" : $"{milliseconds} ms";
    }

    /// <summary>
    /// 在当前线程启动 Host 并处理同步上下文队列，直到 Host 关闭。
    /// 控制台入口应调用此方法，以保持启动流程的线程一致。
    /// </summary>
    public static void Run(IReadOnlyList<string> args, ILog log = null)
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        Run(args, cancellationTokenSource, log);
    }

    /// <summary>
    /// 在当前线程运行 Host；取消后等待 Process 和 Scene 关闭，再正常返回。
    /// </summary>
    public static void Run(IReadOnlyList<string> args, CancellationTokenSource cancellationTokenSource, ILog log = null)
    {
        var cancellationToken = cancellationTokenSource.Token;
        
        ConsoleCancelEventHandler onCancel = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellationTokenSource.Cancel();
        };
        
        try
        {
            Console.CancelKeyPress += onCancel;
            SynchronizationContext.Run(token => RunAsync(args, log, token), cancellationToken);
        }
        catch (OperationCanceledException e) when (
            cancellationToken.IsCancellationRequested && e.CancellationToken == cancellationToken)
        {
            // 调用方请求停止属于正常退出；其他启动或清理异常仍然向外传播。
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }

    /// <summary>
    /// 异步运行 Host；需要固定线程时，由调用方安装并驱动同步上下文，或使用 Run。
    /// </summary>
    private static async Task RunAsync(IReadOnlyList<string> args, ILog log, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        
        // 解析命令行参数
        if (await new ServerCommand().Parse(args).InvokeAsync(cancellationToken: cancellationToken) != 0 || CommandLineOptions == null)
        {
            return;
        }
        
        // 初始化Log系统
        Log.Initialize(CommandLineOptions.ProcessId.ToString(), CommandLineOptions.RuntimeMode, log);
        // 加载Fantasy.jsonc配置文件
        await Config.Initialize(CommandLineOptions.ConfigPath);
        // 启动参数优先于配置文件
        if (!string.IsNullOrEmpty(CommandLineOptions.Discovery))
        {
            Config.Discovery.Provider = CommandLineOptions.Discovery;
        }
        // 精度处理（只针对Windows下有作用、其他系统没有这个问题、一般也不会用Windows来做服务器的）
        WinPeriod.Initialize();
        // 初始化框架内的源生成器逻辑
        await new Fantasy_Next_Server_AssemblyInitializer().Initialize();
        // 打印信息
        LogFantasyVersion();

        try
        {
            _taskCompletionSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            
            // 启动服务发现，第一次全量同步完成后再启动 Scene，否则刚启动就发出的消息找不到目标
            await StartDiscovery(cancellationToken);
            
            // 启动Process
            await StartProcess(cancellationToken);
            
            if (Processes.Count == 0)
            {
                throw new InvalidOperationException("No Process was started.");
            }

            // Scene 都已经开始监听，再注册到服务发现
            await RegisterScenes(cancellationToken);

            await _taskCompletionSource.Task.WaitAsync(cancellationToken);
        }
        finally
        {
            // 清理不使用已取消的令牌，允许异步清理在当前上下文完整执行。
            await CloseAsync();
        }
    }

    // 可能在某个 Scene 的线程上被调用（例如 GM 消息的处理器）：关闭流程会销毁这个 Scene 并关掉它的上下文，
    // 留在上面执行的话 await 之后的后半段就没有地方跑了（Run 也就永远不返回），所以统一放到线程池里执行。
    public static Task CloseAsync() => Task.Run(CloseCoreAsync);

    private static async Task CloseCoreAsync()
    {
        Exception failure = null;

        try
        {
            // 先注销：其他进程不再往这里发新消息，再关闭 Scene。
            foreach (var endpoint in RegisteredScenes)
            {
                SceneDirectory.Unpin(endpoint.SceneId);

                try
                {
                    await _discovery.DeregisterAsync(endpoint, CancellationToken.None);
                }
                catch (Exception e)
                {
                    failure ??= e;
                }
            }
            
            RegisteredScenes.Clear();
            
            // 一个 Process 关闭失败不能让其余的不关闭：全部尝试一遍，最后再把第一个异常抛出去。
            foreach (var process in Processes)
            {
                try
                {
                    await process.Close();
                }
                catch (Exception e)
                {
                    failure ??= e;
                }
            }
        }
        finally
        {
            // 无论上面是否出错，都要停掉所有 Scene 线程并让 Run 返回，否则进程会挂着退不出去。
            Processes.Clear();
            Scene_ThreadScheduler.Close();

            if (_discovery != null)
            {
                try
                {
                    await _discovery.DisposeAsync();
                }
                catch (Exception e)
                {
                    failure ??= e;
                }

                _discovery = null;
            }

            SceneDirectory.Clear();
            LocalEndpoints.Clear();
            _epoch = 0;
            // 还没有启动过（Run 尚未走到创建它的那一步）时为 null。
            _taskCompletionSource?.TrySetResult();
        }

        if (failure != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static async Task StartDiscovery(CancellationToken cancellationToken)
    {
        var provider = Config.Discovery.Provider;

        if (!Config.Discovery.Enabled)
        {
            _discovery = new StaticSceneDiscovery();
        }
        else if (DiscoveryFactories.TryGetValue(provider, out var factory))
        {
            _discovery = factory(Config.Discovery) ?? throw new InvalidOperationException($"Scene discovery '{provider}' factory returned null.");
        }
        else
        {
            throw new NotSupportedException($"Scene discovery '{provider}' is not registered; call Host.AddSceneDiscovery before Host.Run.");
        }

        await _discovery.StartAsync(SceneDirectory.Sink, cancellationToken);

        if (Config.Discovery.Enabled)
        {
            _epoch = DateTime.UtcNow.Ticks;
        }
    }

    /// <summary>
    /// 本地 Scene 在服务发现里的记录；没有打开服务发现时返回 null。由 Scene.CreateAsync 在 Scene 开始监听后调用。
    /// </summary>
    internal static SceneEndpoint LocalEndpoint(ConfigTable.SceneConfig scene, ConfigTable.MachineConfig machine)
    {
        if (_epoch == 0)
        {
            return null;
        }

        var innerIP = Config.Discovery.AdvertiseIP.Length > 0 ? Config.Discovery.AdvertiseIP : machine.InnerBindIP;
        var address = IPAddress.Parse(innerIP);

        if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        {
            throw new InvalidOperationException($"Machine {machine.Id} innerBindIP {innerIP} cannot be connected to by other processes; set discovery.advertiseIP.");
        }

        var endpoint = SceneEndpoint.Create(scene, machine, innerIP, _epoch);
        LocalEndpoints[scene.Id] = endpoint;
        return endpoint;
    }

    /// <summary>
    /// 让 Host.Run 以这个异常结束：先关闭全部 Scene，再把异常抛给调用方。可以在任意线程调用。
    /// </summary>
    internal static void Fail(Exception exception)
    {
        _taskCompletionSource?.TrySetException(exception);
    }

    private static async Task RegisterScenes(CancellationToken cancellationToken)
    {
        // 只用配置表时目录里已经有全部 Scene
        if (!Config.Discovery.Enabled)
        {
            return;
        }

        foreach (var process in Processes)
        {
            // 按 SceneId 顺序注册，日志和注册中心里的顺序每次都一样。
            foreach (var scene in process.Scenes.OrderBy(scene => scene.SceneConfigId))
            {
                var endpoint = LocalEndpoints[scene.SceneConfigId];
                await _discovery.RegisterAsync(endpoint, cancellationToken);
                RegisteredScenes.Add(endpoint);
            }
        }
    }

    private static async Task StartProcess(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        
        if (CommandLineOptions.StartupGroup != 0)
        {
            foreach (var processConfig in Config.Server.GetProcessesInStartupOrder(CommandLineOptions.StartupGroup))
            {
                var process = await Process.Create(processConfig.Id);
                if (process != null)
                {
                    Processes.Add(process);
                }
            }

            return;
        }

        switch (CommandLineOptions.RuntimeMode)
        {
            case "Develop":
            {
                foreach (var processConfig in Config.Server.GetProcessesInStartupOrder())
                {
                    var process = await Process.Create(processConfig.Id);
                    if (process != null)
                    {
                        Processes.Add(process);
                    }
                }
                return;
            }
            case "Release":
            {
                var process = await Process.Create(CommandLineOptions.ProcessId);
                if (process != null)
                {
                    Processes.Add(process);
                }
                return;
            }
            default:
            {
                throw new NotSupportedException($"不支持的 RuntimeMode 类型：{CommandLineOptions.RuntimeMode}");
            }
        }
    }
}
