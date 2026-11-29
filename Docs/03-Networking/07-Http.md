# HTTP 服务

把一个 Scene 的外网协议设成 `HTTP`，框架就在这个 Scene 上启动一个 ASP.NET Core 服务（Kestrel + MVC 控制器）。控制器按 ASP.NET Core 的方式写，框架额外做了这些事：

- 控制器从已注册的程序集里自动发现，热重载时跟着更新；
- 控制器的构造函数可以直接注入所属的 `Scene`；
- Action 在 Scene 线程上执行，可以直接访问 Scene 的组件、定时器和实体，不用加锁；
- ASP.NET Core 的警告和错误写进 Fantasy 的日志。

典型用途：GM 后台、运营接口、登录和账号服务、第三方回调（支付、渠道）、健康检查。HTTP Scene 没有 `Session`，所以对外的接口只能写成控制器，不能用 `[Message]` 消息处理器。可运行的示例见 `Demo/Http`。

## 1. 配置

不需要额外的工程配置：`Fantasy-Next.Server` 已经引用了 ASP.NET Core，业务工程不用再加引用，也不用改成 `Microsoft.NET.Sdk.Web`。HTTP 服务完全由 `Fantasy.jsonc` 里 Scene 的配置决定：

```jsonc
"machines": [
  {
    "id": 1,
    "outerIP": "127.0.0.1",
    "outerBindIP": "127.0.0.1",   // HTTP 监听的本机地址。只绑 127.0.0.1 时只能本机访问，对外要绑网卡地址或 0.0.0.0；IPv6 写 ::1，不加方括号
    "innerBindIP": "127.0.0.1",
    "processes": [
      {
        "id": 1,
        "scenes": [
          // 一个 Scene 只有一种外网协议，要同时提供 TCP 和 HTTP 就配两个 Scene：
          // Gate 用 TCP 接游戏客户端，Web 用 HTTP 提供后台接口，Map 不对外。
          { "id": 1, "world": 1, "type": "Gate", "innerPort": 10001, "outer": { "protocol": "TCP",  "port": 20000 } },
          { "id": 2, "world": 1, "type": "Map",  "innerPort": 10002 },
          // protocol 写 "HTTP"（区分大小写）。type 叫什么都行，"Web" 只是惯例，HttpLifecycle 和协议归属都按它匹配。
          // innerPort 也必须写。同一台机器上所有 innerPort 和 outer.port 一起查重，冲突时启动报 "... conflicts on machine ..."。
          { "id": 3, "world": 1, "type": "Web",  "innerPort": 10003, "outer": { "protocol": "HTTP", "port": 20001 } }
        ]
      }
    ]
  }
]
```

框架只监听**明文 HTTP**，配置里没有证书选项。对公网提供 HTTPS 时，在前面放 Nginx 等反向代理终止 TLS。

**启动时机**：Scene 的 `SceneLifecycle.OnCreate` 完成后，HTTP 服务在 Scene 线程上**异步启动**，所以 `Startup Complete` 之后端口可能还没开始监听。以这条日志为准：

```text
SceneConfigId = 3 HTTPServer Listen http://127.0.0.1:20001/
```

端口被占用、`HttpLifecycle` 冲突或抛异常时，这时 Scene 已经创建完成，**只记一条错误日志** `HTTPServer 启动失败，监听地址 ...`，进程和其他 Scene 照常运行，上线后要留意这条日志。只有 `outerBindIP` 格式写错时，Scene 创建会直接失败。Scene 释放时 HTTP 服务一起停止，端口关闭。

## 2. 控制器

就是普通的 ASP.NET Core MVC 控制器，路由、参数绑定、模型校验、`IActionResult` 都照常用：

```csharp
using Fantasy.Tasks;
using Microsoft.AspNetCore.Mvc;

namespace Fantasy;

// 不需要任何 Fantasy 特性，也不用在 Program.cs 里 AddControllers / MapControllers，框架都做了。
// 控制器只从已注册的程序集里找，也就是调用过 <程序集名>_AssemblyInitializer.Initialize() 的程序集。所有接口都 404 时，先查这一点。
// 配了多个 HTTP Scene 时，每个都会暴露全部控制器。
[ApiController]
[Route("api/demo")]
public sealed class DemoController(Scene scene) : ControllerBase // 构造函数注入所属的 Scene；HttpLifecycle 里注册的服务也能这样注入
{
    // 返回对象时按 JSON 输出，字段名保持 PascalCase：{"Message":"...","SceneType":"Web","SceneConfigId":3}
    [HttpGet("hello")]
    public object Hello() => new { Message = "你好", scene.SceneType, scene.SceneConfigId };

    // DTO 的属性必须是 public 且有 set 或 init，字段和只读属性绑定不上。
    public sealed class EchoRequest
    {
        public string Text { get; set; }
        public int Repeat { get; set; } = 1;
    }

    // 请求体是 JSON，属性名不区分大小写，{"text":"a"} 和 {"Text":"a"} 都能绑定。
    // 请求没带 Content-Type: application/json 时返回 415；JSON 格式错误或类型不匹配，[ApiController] 自动返回 400，并说明原因。
    // HTTP 是不可信的外部输入，在这里校验参数。
    [HttpPost("echo")]
    public IActionResult Echo([FromBody] EchoRequest request)
    {
        if (string.IsNullOrEmpty(request.Text) || request.Repeat is < 1 or > 10)
        {
            return BadRequest("Text 不能为空，Repeat 在 1 到 10 之间");
        }
        return Ok(new { Text = string.Concat(Enumerable.Repeat(request.Text, request.Repeat)) });
    }

    // Action 可以是同步方法，也可以返回 Task / Task<T> / FTask / FTask<T>。在 Scene 线程上推荐用 FTask。
    [HttpGet("wait")]
    public async FTask<IActionResult> Wait(int ms = 500)
    {
        await scene.TimerScheduler.WaitAsync(ms); // await 之后仍然在 Scene 线程上
        return Ok(new { OnSceneThread = System.Threading.SynchronizationContext.Current == scene.Context });
    }
}
```

```bash
curl http://127.0.0.1:20001/api/demo/hello
curl -X POST http://127.0.0.1:20001/api/demo/echo -H "Content-Type: application/json" -d '{"Text":"你好","Repeat":2}'
```

### 线程模型

框架注册了一个全局过滤器 `SceneContextFilter`，把所有 Action 投递到 Scene 线程上执行。旧代码里手动标的 `[ServiceFilter(typeof(SceneContextFilter))]` 可以删掉，留着也不会重复投递。

```text
Kestrel 线程：接收请求 → 路由 → 构造控制器 → 模型绑定、校验 ─Post─▶ Scene 线程：执行 Action（await 之后仍回到 Scene 线程）
Kestrel 线程：序列化返回值 → 写响应 ◀─完成─
```

- **只有 Action 本身在 Scene 线程上**。控制器构造、模型绑定、返回值的 JSON 序列化、中间件都在 ASP.NET Core 的线程上。所以不要在构造函数里读写 Scene 的状态；也不要直接返回 Scene 里会被修改的实体或集合，因为序列化发生在别的线程。要在 Action 里拷贝成 DTO 再返回。
- **Action 占用的是 Scene 线程**。同步阻塞（`Thread.Sleep`、`.Result`、同步 IO）会卡住整个 Scene，包括它的定时器和消息，所以 Action 里只做轻量工作。
- Scene 已经停止（进程正在关闭）时，请求直接返回 **503**。

## 3. HttpLifecycle：注册服务与中间件

要注册服务、加中间件（CORS、认证、授权、限流等）或修改 MVC 选项时，写一个 `HttpLifecycle`。不需要时可以不写，框架用默认配置。

```csharp
using Fantasy.Assembly;
using Fantasy.Network.HTTP;
using Fantasy.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

// [Collectible("Web")] 只用于 type 为 Web 的 Scene，多种用逗号分隔，不写参数对所有 Scene 生效。
// 每种 Scene 最多一个（所有已注册程序集合起来算），多于一个时这个 Scene 的 HTTP 服务启动失败，日志里列出冲突的类名。
// 注意不带参数的 [Collectible] 也算进每种 Scene，再写一个 [Collectible("Web")] 就是两个。
// 由源码生成器的工厂创建，不经过依赖注入：必须有无参构造函数，不能在构造函数里注入依赖。
// 只在 HTTP 服务启动时调用一次，热重载只更新控制器，改了这里要重启服务器。
[Collectible("Web")]
public sealed class WebHttpLifecycle : HttpLifecycle
{
    // 对应 ConfigureServices：注册服务；通过 mvcBuilder 配置 MVC 选项、过滤器、JSON 序列化。在 Scene 线程上调用。
    // 框架在这之前已经配好：监听地址、AddControllers + 全局 SceneContextFilter、JSON 字段名 PascalCase、
    // 注入 Scene、日志转到 Fantasy、替换 IHostLifetime（不让 ASP.NET Core 截获 Ctrl+C / SIGTERM）。一般不用再改这些。
    protected override async FTask OnConfigureServices(Scene scene, WebApplicationBuilder builder, IMvcBuilder mvcBuilder)
    {
        // 正式环境把 AllowAnyOrigin 换成具体地址，比如 policy.WithOrigins("https://gm.example.com")。
        builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

        // 想让响应也输出 camelCase：后注册的配置在框架之后执行，会覆盖它。读取请求体本来就不区分大小写。
        // mvcBuilder.AddJsonOptions(options => options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
        await FTask.CompletedTask;
    }

    // 对应 Configure：加中间件。中间件按这里添加的顺序执行（比如 UseCors 要在 UseAuthentication / UseAuthorization 之前），
    // 这个方法返回后框架才调用 MapControllers()。两个方法在同一个实例上调用，可以用字段在它们之间传数据。
    // 中间件运行在 ASP.NET Core 的线程上，不要在中间件里访问 Scene 的状态。
    protected override async FTask OnConfigureApplication(Scene scene, WebApplication application)
    {
        application.UseCors();
        await FTask.CompletedTask;
    }
}
```

## 4. 调用其他 Scene

Action 在 Scene 线程上，可以直接用 `scene.PeerMessenger` 给其他 Scene 发消息，用法见 [服务器间通信](05-InnerMessaging.md)。最常见的错误是**协议归属漏写 `Web`**：Map 能收到、能处理请求，但 Web 认不出响应的协议号，`Call` 会立刻抛异常，提示“这个协议没有标注 'Web'”。

```protobuf
// Inner/WebMap.proto：请求和响应两端都要注册，归属同时写 Web 和 Map
option (NetworkProtocol) = "Web,Map";

message W2M_QueryMapRequest // IPeerRequest,M2W_QueryMapResponse
{
	string Tag = 1;
}
message M2W_QueryMapResponse // IPeerResponse
{
	string Tag = 1;
}
```

```csharp
[ApiController]
[Route("api/gm")]
public sealed class GmController(Scene scene) : ControllerBase
{
    [HttpGet("map")]
    public async FTask<IActionResult> QueryMap(string tag = "ping")
    {
        var maps = Config.Server.GetSceneBySceneType("Map");
        if (maps.Count == 0) return NotFound("没有配置 Map");

        try
        {
            // await 期间 Scene 线程是空闲的，可以并发处理其他请求。
            var result = await scene.PeerMessenger.Call(maps[0].PeerId, new W2M_QueryMapRequest { Tag = tag });
            if (result.ErrorCode != 0 || result is not M2W_QueryMapResponse response)
            {
                return StatusCode(502, $"Map 返回错误码 {result.ErrorCode}");
            }
            return Ok(new { response.Tag }); // 在 Scene 线程上把要的数据拷出来再返回
        }
        catch (Exception e)
        {
            // 超时（20 秒）、连接断开、协议没标注 Web 都会抛异常。转成合适的状态码，不要把内部异常直接返回给调用方。
            Log.Error(e);
            return StatusCode(503, "Map 暂时不可用");
        }
    }
}

// Map 上的处理器照常写
[Message("Map")]
public sealed class W2M_QueryMapRequestHandler : PeerRPC<Scene, W2M_QueryMapRequest, M2W_QueryMapResponse>
{
    protected override async FTask Run(Scene scene, W2M_QueryMapRequest request, M2W_QueryMapResponse response, Action reply)
    {
        response.Tag = $"{scene.SceneType}:{scene.SceneConfigId}:{request.Tag}";
        await FTask.CompletedTask;
    }
}
```

反过来，Web Scene 也可以接收其他 Scene 的内网消息：用 `[Message("Web")]` 标 `Peer` / `PeerRPC` 处理器，协议归属同样写两端。处理器在 Web 的 Scene 线程上执行，可以更新 Scene 上的状态，供之后的 HTTP 请求读取。

## 5. 热重载、日志与关闭

**热重载**：控制器跟着程序集的注册和卸载自动更新，不用重启 HTTP 服务。注册新程序集后，它的控制器立即可以访问；重新加载同名程序集时，旧控制器换成新版本；调用生成的 `Unregister()` 或卸载可回收的 `AssemblyLoadContext` 后，对应控制器下线，访问返回 404。框架会清理 MVC、System.Text.Json 对旧类型的缓存，旧的 `AssemblyLoadContext` 能被回收。`HttpLifecycle` 不会热重载。见 [热重载](../05-Advanced/04-HotReload.md)。

**日志**：
- ASP.NET Core 的日志只转 Warning 及以上，带 `[HTTP]` 前缀写进 Fantasy 日志，见 [日志系统 · HTTP 服务的日志](../02-Server/04-Logging.md#3-http-服务的日志)。
- 控制器里没捕获的异常，请求返回 **500**，异常写进错误日志。
- ASP.NET Core 的运行环境设为 `Development`（由它自己的环境变量决定，和 Fantasy 的 `--runtimeMode` 无关）时，框架启用 `UseDeveloperExceptionPage()`，500 响应里会带异常详情。

**关闭**：框架替换了 ASP.NET Core 默认的 `IHostLifetime`，Ctrl+C 和 SIGTERM 都不会被 ASP.NET Core 截获：Ctrl+C 照常走 `Host` 的关闭流程，SIGTERM 照常结束进程。要让 SIGTERM 也走完整的关闭流程（执行 `OnDestroy`），和普通服务器一样自己注册，见 [命令行参数与部署 · 处理 SIGTERM](../02-Server/02-CommandLine.md#处理-sigtermdocker--systemd--kill)。

## 相关文档

- [Fantasy.jsonc 配置详解](../02-Server/01-Configuration.md)
- [服务器间通信（PeerMessenger）](05-InnerMessaging.md)
- [日志系统](../02-Server/04-Logging.md)
- [Scene 与生命周期](../02-Server/03-SceneAndLifecycle.md)
- [热重载](../05-Advanced/04-HotReload.md)
