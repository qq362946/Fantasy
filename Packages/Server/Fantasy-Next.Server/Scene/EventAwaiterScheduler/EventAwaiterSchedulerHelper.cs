using System.Runtime.CompilerServices;
using Fantasy.EventAwaiter;
using Fantasy.Tasks;

namespace Fantasy;

/// <summary>
/// EventAwaiterScheduler 的 Scene 扩展方法。
/// </summary>
public static class EventAwaiterSchedulerHelper
{
    /// <summary>
    /// 等待指定类型的事件
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="cancellationToken">取消令牌，用于提前取消等待</param>
    /// <typeparam name="T">事件类型，必须为值类型</typeparam>
    /// <returns>返回包含事件数据和状态的结果（Success/Cancel/Destroy）</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FTask<EventAwaiterResult<T>> WaitEvent<T>(this Scene scene, FCancellationToken cancellationToken = null) where T : struct
    {
        return scene.AwaiterScheduler.Wait<T>(cancellationToken);
    }

    /// <summary>
    /// 等待指定类型的事件，带超时控制
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="timeout">超时时间（毫秒），必须大于 0</param>
    /// <param name="cancellationToken">取消令牌，用于提前取消等待</param>
    /// <typeparam name="T">事件类型，必须为值类型</typeparam>
    /// <returns>返回包含事件数据和状态的结果（Success/Timeout/Cancel/Destroy）</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FTask<EventAwaiterResult<T>> WaitEvent<T>(this Scene scene, int timeout, FCancellationToken cancellationToken = null) where T : struct
    {
        return scene.AwaiterScheduler.Wait<T>(timeout, cancellationToken);
    }

    /// <summary>
    /// 通知所有等待该类型事件的等待者
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="obj">事件数据</param>
    /// <typeparam name="T">事件类型，必须为值类型</typeparam>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void NotifyEvent<T>(this Scene scene, T obj) where T : struct
    {
        scene.AwaiterScheduler.Notify(obj);
    }
}
