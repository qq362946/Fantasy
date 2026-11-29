namespace Fantasy.Timer;

/// <summary>
/// 同一时刻读到的两个时钟的快照，通过 <see cref="Fantasy.TimerScheduler.Now"/> 获取。
/// <para>
/// TimerScheduler 内部用单调时钟计时（不受系统时间被校正或修改的影响），而 OnceTillTimer / WaitTillAsync
/// 接收的 tillTime 是墙上时钟的绝对时间戳，必须先换算。两个时钟的毫秒边界并不同步，
/// 如果每次调用都各读一次时钟再换算，同一个 tillTime 算出的到期时间可能相差 1 毫秒。
/// </para>
/// <para>
/// 把同一个快照传给多次调用，换算就只依赖这个快照和 tillTime：
/// 相同的 tillTime 一定得到完全相同的到期时间，并严格按注册顺序触发。
/// </para>
/// </summary>
public readonly struct TimerNow
{
    /// <summary>
    /// 单调时钟的毫秒数，只用于 TimerScheduler 内部计时，不是时间戳
    /// </summary>
    internal readonly long Monotonic;
    /// <summary>
    /// 墙上时钟的毫秒时间戳，与 TimeHelper.Now 同一基准
    /// </summary>
    internal readonly long Wall;

    internal TimerNow(long monotonic, long wall)
    {
        Monotonic = monotonic;
        Wall = wall;
    }
}
