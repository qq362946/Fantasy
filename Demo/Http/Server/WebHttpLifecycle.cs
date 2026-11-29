using Fantasy.Assembly;
using Fantasy.Network.HTTP;
using Fantasy.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Fantasy;

/// <summary>
/// Web Scene 的 HTTP 配置：允许浏览器里其他网页跨域调用这些接口（CORS）。
/// 每种 Scene 只能有一个 HttpLifecycle；不需要额外配置时可以不写。只在服务器启动时执行一次。
/// </summary>
[Collectible("Web")]
public sealed class WebHttpLifecycle : HttpLifecycle
{
    /// <summary>
    /// 注册服务（ConfigureServices 阶段）。
    /// </summary>
    protected override async FTask OnConfigureServices(Scene scene, WebApplicationBuilder builder, IMvcBuilder mvcBuilder)
    {
        // 演示用，允许任何来源；正式项目里换成自己网页的地址，比如 policy.WithOrigins("https://gm.example.com")。
        builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));
        await FTask.CompletedTask;
    }

    /// <summary>
    /// 添加中间件（Configure 阶段），顺序就是这里写的顺序；返回之后框架才映射控制器。
    /// </summary>
    protected override async FTask OnConfigureApplication(Scene scene, WebApplication application)
    {
        application.UseCors();
        await FTask.CompletedTask;
    }
}
