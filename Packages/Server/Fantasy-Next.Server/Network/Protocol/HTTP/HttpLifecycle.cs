using Fantasy.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
// ReSharper disable CheckNamespace

namespace Fantasy.Network.HTTP;

/// <summary>
/// 一种 Scene 的 HTTP 服务配置。继承它、重写用得到的方法，再标上 <see cref="Fantasy.Assembly.CollectibleAttribute"/>（指定 Scene，如 [Collectible("Web")]），
/// 框架启动这个 Scene 的 HTTP 服务时自动调用。没有提供时使用默认配置。
/// 同一种 Scene 只能有一个，中间件的顺序就是在 <see cref="OnConfigureApplication"/> 里添加的顺序。
/// 两个方法都在 Scene 线程上调用，只在 HTTP 服务启动时调用一次：热重载后控制器会更新，但这里的配置要重启服务器才生效。
/// </summary>
public abstract class HttpLifecycle
{
    /// <summary>
    /// 注册依赖注入的服务、配置 MVC（选项、过滤器、JSON 序列化等），对应 ASP.NET Core 的 ConfigureServices 阶段。
    /// </summary>
    /// <param name="scene">HTTP 服务所属的 Scene。</param>
    /// <param name="builder">用于配置服务容器。</param>
    /// <param name="mvcBuilder">用于配置 MVC。</param>
    protected internal virtual async FTask OnConfigureServices(Scene scene, WebApplicationBuilder builder, IMvcBuilder mvcBuilder) => await FTask.CompletedTask;

    /// <summary>
    /// 添加中间件（CORS、认证、授权等），对应 ASP.NET Core 的 Configure 阶段。这个方法返回之后才映射控制器。
    /// </summary>
    /// <param name="scene">HTTP 服务所属的 Scene。</param>
    /// <param name="application">用于配置请求管道和中间件。</param>
    protected internal virtual async FTask OnConfigureApplication(Scene scene, WebApplication application) => await FTask.CompletedTask;
}
