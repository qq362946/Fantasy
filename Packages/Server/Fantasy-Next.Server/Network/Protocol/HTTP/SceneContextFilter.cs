using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
// ReSharper disable CheckNamespace

namespace Fantasy.Network.HTTP;

/// <summary>
/// 让控制器的 Action 在 Scene 线程上执行，Action 里可以直接访问 Scene 和它的实体。
/// 只有 Action 本身在 Scene 线程上：控制器的构造、模型绑定、返回结果的序列化仍在 ASP.NET Core 的线程上。
/// </summary>
public sealed class SceneContextFilter : IAsyncActionFilter
{
    private readonly Scene _scene;

    public SceneContextFilter(Scene scene)
    {
        _scene = scene;
    }

    public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var sceneContext = _scene.Context;

        // 已经在 Scene 线程上（比如全局过滤器之外又加了 [ServiceFilter]）。
        if (System.Threading.SynchronizationContext.Current == sceneContext)
        {
            return next();
        }

        return RunOnSceneAsync(sceneContext, context, next);
    }

    private static async Task RunOnSceneAsync(SynchronizationContext sceneContext, ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        sceneContext.Post(() => _ = RunAsync());

        // Scene 已经停止时投递的回调不会执行，这里要能结束，不然请求会一直挂到 Kestrel 关闭超时。
        if (await Task.WhenAny(completed.Task, sceneContext.Closed).ConfigureAwait(false) != completed.Task)
        {
            context.Result = new StatusCodeResult(503);
            return;
        }

        await completed.Task.ConfigureAwait(false);

        async Task RunAsync()
        {
            try
            {
                // 在 Scene 线程上调用，Action 里 await 之后也会回到 Scene 线程。
                await next();
            }
            catch (Exception e)
            {
                completed.TrySetException(e);
                return;
            }

            completed.TrySetResult();
        }
    }
}
