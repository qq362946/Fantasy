using System.Runtime.CompilerServices;
using Fantasy.Tasks;
using Fantasy.Timer;

namespace Fantasy;

/// <summary>
/// TimerScheduler 的 Scene 扩展方法。
/// </summary>
public static class TimerSchedulerHelper
{
    /// <summary>
    /// 异步等待指定时间。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="time">等待的时间长度（毫秒）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>等待是否成功。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FTask<bool> WaitAsync(this Scene scene, long time, FCancellationToken cancellationToken = null)
    {
        return scene.TimerScheduler.WaitAsync(time, cancellationToken);
    }

    /// <summary>
    /// 异步等待直到指定的墙上时间。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="tillTime">目标时间（毫秒时间戳）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>等待是否成功。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FTask<bool> WaitTillAsync(this Scene scene, long tillTime, FCancellationToken cancellationToken = null)
    {
        return scene.TimerScheduler.WaitTillAsync(tillTime, cancellationToken);
    }

    /// <summary>
    /// 以给定的时间快照为基准，异步等待直到指定的墙上时间。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="now">时间快照，通过 TimerScheduler.Now 获取。</param>
    /// <param name="tillTime">目标时间（毫秒时间戳）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>等待是否成功。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FTask<bool> WaitTillAsync(this Scene scene, TimerNow now, long tillTime, FCancellationToken cancellationToken = null)
    {
        return scene.TimerScheduler.WaitTillAsync(now, tillTime, cancellationToken);
    }

    /// <summary>
    /// 创建一次性计时器，指定时间后执行回调。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="time">延迟时间（毫秒）。</param>
    /// <param name="action">回调。</param>
    /// <returns>计时器 Id。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long OnceTimer(this Scene scene, long time, Action action)
    {
        return scene.TimerScheduler.OnceTimer(time, action);
    }

    /// <summary>
    /// 创建一次性计时器，指定时间后发布计时器事件。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="time">延迟时间（毫秒）。</param>
    /// <param name="timerHandlerType">计时器事件数据。</param>
    /// <typeparam name="T">计时器事件类型（值类型）。</typeparam>
    /// <returns>计时器 Id。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long OnceTimer<T>(this Scene scene, long time, T timerHandlerType) where T : struct
    {
        return scene.TimerScheduler.OnceTimer(time, timerHandlerType);
    }

    /// <summary>
    /// 创建一次性计时器，到达指定墙上时间后执行回调。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="tillTime">目标时间（毫秒时间戳）。</param>
    /// <param name="action">回调。</param>
    /// <returns>计时器 Id。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long OnceTillTimer(this Scene scene, long tillTime, Action action)
    {
        return scene.TimerScheduler.OnceTillTimer(tillTime, action);
    }

    /// <summary>
    /// 以给定的时间快照为基准，创建一次性计时器，到达指定墙上时间后执行回调。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="now">时间快照，通过 TimerScheduler.Now 获取。</param>
    /// <param name="tillTime">目标时间（毫秒时间戳）。</param>
    /// <param name="action">回调。</param>
    /// <returns>计时器 Id。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long OnceTillTimer(this Scene scene, TimerNow now, long tillTime, Action action)
    {
        return scene.TimerScheduler.OnceTillTimer(now, tillTime, action);
    }

    /// <summary>
    /// 创建一次性计时器，到达指定墙上时间后发布计时器事件。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="tillTime">目标时间（毫秒时间戳）。</param>
    /// <param name="timerHandlerType">计时器事件数据。</param>
    /// <typeparam name="T">计时器事件类型（值类型）。</typeparam>
    /// <returns>计时器 Id。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long OnceTillTimer<T>(this Scene scene, long tillTime, T timerHandlerType) where T : struct
    {
        return scene.TimerScheduler.OnceTillTimer(tillTime, timerHandlerType);
    }

    /// <summary>
    /// 以给定的时间快照为基准，创建一次性计时器，到达指定墙上时间后发布计时器事件。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="now">时间快照，通过 TimerScheduler.Now 获取。</param>
    /// <param name="tillTime">目标时间（毫秒时间戳）。</param>
    /// <param name="timerHandlerType">计时器事件数据。</param>
    /// <typeparam name="T">计时器事件类型（值类型）。</typeparam>
    /// <returns>计时器 Id。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long OnceTillTimer<T>(this Scene scene, TimerNow now, long tillTime, T timerHandlerType) where T : struct
    {
        return scene.TimerScheduler.OnceTillTimer(now, tillTime, timerHandlerType);
    }

    /// <summary>
    /// 创建重复计时器，每隔指定时间执行一次回调。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="time">间隔时间（毫秒）。</param>
    /// <param name="action">回调。</param>
    /// <returns>计时器 Id。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long RepeatedTimer(this Scene scene, long time, Action action)
    {
        return scene.TimerScheduler.RepeatedTimer(time, action);
    }

    /// <summary>
    /// 创建重复计时器，每隔指定时间发布一次计时器事件。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="time">间隔时间（毫秒）。</param>
    /// <param name="timerHandlerType">计时器事件数据。</param>
    /// <typeparam name="T">计时器事件类型（值类型）。</typeparam>
    /// <returns>计时器 Id。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long RepeatedTimer<T>(this Scene scene, long time, T timerHandlerType) where T : struct
    {
        return scene.TimerScheduler.RepeatedTimer(time, timerHandlerType);
    }

    /// <summary>
    /// 移除计时器，并把 timerId 置为 0。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="timerId">计时器 Id。</param>
    /// <returns>是否移除成功。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool RemoveTimer(this Scene scene, ref long timerId)
    {
        return scene.TimerScheduler.Remove(ref timerId);
    }

    /// <summary>
    /// 移除计时器。
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="timerId">计时器 Id。</param>
    /// <returns>是否移除成功。</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool RemoveTimer(this Scene scene, long timerId)
    {
        return scene.TimerScheduler.Remove(timerId);
    }
}
