using System.Net;
using System.Reflection;
using System.Reflection.Metadata;
using Fantasy.Assembly;
using Fantasy.Helper;
using Fantasy.Network.Message;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
// ReSharper disable CheckNamespace

namespace Fantasy.Network.HTTP;

/// <summary>
/// HTTP 服务器，基于 ASP.NET Core（Kestrel + MVC 控制器），只用于外网。
/// 控制器来自所有注册到框架的程序集，程序集热重载时会跟着更新；控制器默认都在 Scene 线程上执行（见 <see cref="SceneContextFilter"/>）。
/// 控制器可以在构造函数里注入 <see cref="Scene"/>；服务和中间件的配置写在 <see cref="HttpLifecycle"/> 里。
/// HTTP 没有连接通道，所以 MessageScheduler 为 null，RemoveChannel 什么都不做。
/// </summary>
internal sealed class HTTPServerNetwork : IServerNetwork, IAssemblyLifecycle
{
    private WebApplication _application;
    private ApplicationPartManager _partManager;
    private readonly ControllerChangeProvider _changeProvider = new ControllerChangeProvider();

    public Scene Scene { get; }
    public bool IsDisposed { get; private set; }
    public NetworkTarget NetworkTarget => NetworkTarget.Outer;
    public INetworkMessageScheduler MessageScheduler => null;
    public SynchronizationContext Context { get; }

    internal HTTPServerNetwork(Scene scene, SynchronizationContext context)
    {
        Scene = scene;
        Context = context;
    }

    public void Listen(string address)
    {
        // 地址格式不对时在这里就抛出，和其他协议一样让 Scene 创建失败。
        var endPoint = IPEndPointHelper.Parse(address, true);
        // HttpLifecycle 要在 Scene 线程上调用，所以投递过去再启动。
        Context.Post(() => _ = StartAsync(endPoint));
    }

    /// <summary>
    /// 在 Scene 线程上执行，await 之后回到 Scene 线程。
    /// 启动失败（比如端口被占用）只能记日志：这时 Scene 已经创建完了，没法再让它失败。
    /// </summary>
    private async Task StartAsync(IPEndPoint endPoint)
    {
        WebApplication application = null;

        try
        {
            var lifecycle = FindLifecycle();
            var builder = WebApplication.CreateBuilder();

            // ASP.NET Core 的警告和错误写到 Fantasy 的日志里，控制器里没捕获的异常也能看到。
            builder.Logging.ClearProviders();
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            builder.Logging.AddProvider(new HttpLoggerProvider());

            // ASP.NET Core 默认的 ConsoleLifetime 会截住 Ctrl+C 和 SIGTERM，只停掉 HTTP 服务、不让进程退出。
            // HTTP 服务跟着 Scene 启动和释放，进程的退出信号交给 Fantasy 的 Host 处理。
            builder.Services.AddSingleton<IHostLifetime, SceneHostLifetime>();

            // 直接交给 Kestrel 监听，IPv6 地址不用再拼方括号。
            builder.WebHost.ConfigureKestrel(options => options.Listen(endPoint));

            // 控制器通过构造函数拿到 Scene。
            builder.Services.AddSingleton(Scene);
            // 全局过滤器：所有控制器都在 Scene 线程上执行。
            builder.Services.AddSingleton<SceneContextFilter>();
            // 程序集热重载后通知 MVC 重新扫描控制器。
            builder.Services.AddSingleton<IActionDescriptorChangeProvider>(_changeProvider);

            var mvcBuilder = builder.Services
                .AddControllers(options => options.Filters.AddService<SceneContextFilter>())
                .AddJsonOptions(options => options.JsonSerializerOptions.PropertyNamingPolicy = null);

            // 控制器只来自注册到框架的程序集（见 OnLoad），不用 ASP.NET Core 默认加入的入口程序集。
            _partManager = mvcBuilder.PartManager;
            _partManager.ApplicationParts.Clear();

            await lifecycle.OnConfigureServices(Scene, builder, mvcBuilder);

            if (IsDisposed)
            {
                return;
            }

            application = builder.Build();

            if (application.Environment.IsDevelopment())
            {
                application.UseDeveloperExceptionPage();
            }

            await lifecycle.OnConfigureApplication(Scene, application);

            // 端点映射必须在所有中间件之后。
            application.MapControllers();

            // 注册后会立即对所有已经加载的程序集调用 OnLoad。
            await AssemblyLifecycle.Add(this);
            await application.StartAsync();

            if (IsDisposed)
            {
                // 启动期间 Scene 被释放了。
                _ = StopAsync(application);
                return;
            }

            _application = application;
            Log.Info($"SceneConfigId = {Scene.SceneConfigId} HTTPServer Listen http://{endPoint}/");
        }
        catch (Exception e)
        {
            Log.Error($"SceneConfigId = {Scene.SceneConfigId} HTTPServer 启动失败，监听地址 {endPoint}：{e}");
            AssemblyLifecycle.Remove(this);

            if (application != null)
            {
                _ = StopAsync(application);
            }
        }
    }

    private sealed class DefaultLifecycle : HttpLifecycle { }

    /// <summary>
    /// 不监听任何进程信号的 IHostLifetime，代替 ASP.NET Core 的 ConsoleLifetime。
    /// </summary>
    private sealed class SceneHostLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>
    /// 从所有已注册的程序集里找这种 Scene 的 <see cref="HttpLifecycle"/>；没有时用默认配置，多于一个时启动失败。
    /// </summary>
    private HttpLifecycle FindLifecycle()
    {
        var lifecycles = AssemblyManifest.Manifests.Values
            .SelectMany(manifest => manifest.CreateCollected<HttpLifecycle>(Scene.SceneType))
            .ToList();

        return lifecycles.Count switch
        {
            0 => new DefaultLifecycle(),
            1 => lifecycles[0],
            _ => throw new InvalidOperationException(
                $"Scene '{Scene.SceneType}' 有 {lifecycles.Count} 个 HttpLifecycle，只能有一个：{string.Join("、", lifecycles.Select(lifecycle => lifecycle.GetType().FullName))}")
        };
    }

    public void RemoveChannel(uint channelId) { }

    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;
        AssemblyLifecycle.Remove(this);

        var application = _application;
        _application = null;

        if (application != null)
        {
            _ = StopAsync(application);
        }
    }

    /// <summary>
    /// 在后台停止并释放，不阻塞 Scene 线程。Scene 释放后它的线程可能已经停了，所以不回到 Scene 线程（ConfigureAwait(false)）。
    /// </summary>
    private static async Task StopAsync(WebApplication application)
    {
        try
        {
            await application.StopAsync().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Log.Error(e);
        }

        try
        {
            await application.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Log.Error(e);
        }
    }

    #region 程序集热重载

    // 这两个回调可能在任意线程上被调用，所以改 ApplicationParts 时加锁。
    // MVC 读取 ApplicationParts 时不拿这把锁；第一次扫描控制器和热重载恰好同时发生时可能读到修改中的列表，
    // 下一次变更通知会重新扫描。真遇到问题时改成在 Scene 线程上修改。

    public Task OnLoad(AssemblyManifest assemblyManifest)
    {
        var assembly = assemblyManifest.Assembly;
        var name = assembly.GetName().Name;

        bool removed;

        lock (_partManager)
        {
            // 重新加载同名程序集时框架不会先调用 OnUnload，所以先移除旧版本。
            removed = RemoveParts(part => part.Name == name);

            foreach (var part in ApplicationPartFactory.GetApplicationPartFactory(assembly).GetApplicationParts(assembly))
            {
                _partManager.ApplicationParts.Add(part);
            }
        }

        _changeProvider.Changed();

        if (removed)
        {
            ClearMetadataCaches();
        }

        return Task.CompletedTask;
    }

    public Task OnUnload(AssemblyManifest assemblyManifest)
    {
        var assembly = assemblyManifest.Assembly;
        bool removed;

        lock (_partManager)
        {
            // 只移除这个程序集实例的部件：新版本可能已经先加载进来了。
            removed = RemoveParts(part => part is AssemblyPart assemblyPart && ReferenceEquals(assemblyPart.Assembly, assembly));
        }

        if (removed)
        {
            _changeProvider.Changed();
            ClearMetadataCaches();
        }

        return Task.CompletedTask;
    }

    private bool RemoveParts(Func<ApplicationPart, bool> match)
    {
        var parts = _partManager.ApplicationParts;
        var removed = false;

        for (var i = parts.Count - 1; i >= 0; i--)
        {
            if (match(parts[i]))
            {
                parts.RemoveAt(i);
                removed = true;
            }
        }

        return removed;
    }

    /// <summary>
    /// MVC、System.Text.Json、路由等会把控制器和参数的类型缓存起来，不清掉的话旧程序集卸载不了（内存一直占着）。
    /// .NET 自己的热重载（dotnet watch）就是调用各程序集用 [MetadataUpdateHandler] 声明的 ClearCache / UpdateApplication 来清缓存，这里照做。
    /// 参数传 null 表示清空全部，缓存之后会按需重建。
    /// </summary>
    private static void ClearMetadataCaches()
    {
        foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
        {
            foreach (var attribute in loaded.GetCustomAttributes<MetadataUpdateHandlerAttribute>())
            {
                foreach (var methodName in new[] { "ClearCache", "UpdateApplication" })
                {
                    var method = attribute.HandlerType.GetMethod(methodName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(Type[]) }, null);

                    try
                    {
                        method?.Invoke(null, new object[] { null });
                    }
                    catch (Exception e)
                    {
                        Log.Error($"清理 {attribute.HandlerType.FullName}.{methodName} 的缓存失败：{e}");
                    }
                }
            }
        }
    }

    /// <summary>
    /// 每次 Changed 都让上一个变更令牌失效，MVC 收到后重新扫描控制器、重建路由。
    /// </summary>
    private sealed class ControllerChangeProvider : IActionDescriptorChangeProvider
    {
        private CancellationTokenSource _source = new CancellationTokenSource();

        public IChangeToken GetChangeToken()
        {
            return new CancellationChangeToken(_source.Token);
        }

        public void Changed()
        {
            Interlocked.Exchange(ref _source, new CancellationTokenSource()).Cancel();
        }
    }

    #endregion
}
