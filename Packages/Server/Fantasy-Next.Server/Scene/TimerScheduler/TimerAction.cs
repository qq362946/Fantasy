using Fantasy.Tasks;

namespace Fantasy.Timer;

internal struct TimerAction(long timerId, TimerType timerType, long startTime, long triggerTime, Action callback, FTask<bool> completion)
{
    public long StartTime = startTime;
    
    public readonly long TimerId = timerId;
    public readonly long TriggerTime = triggerTime;
    public readonly Action Callback = callback;
    public readonly FTask<bool> Completion = completion;
    public readonly TimerType TimerType = timerType;
}