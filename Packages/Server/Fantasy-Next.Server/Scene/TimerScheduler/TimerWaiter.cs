using Fantasy.Tasks;

namespace Fantasy.Timer;

/// <summary>
/// 一次带取消令牌的 WaitAsync（池化对象）。
/// 到期和取消两个委托在构造时创建一次，对象池复用时不再分配。
/// </summary>
internal sealed class TimerWaiter : IObjectPool
{
    /// <summary>
    /// 到期回调，作为普通的一次性定时器回调交给 TimerScheduler
    /// </summary>
    public readonly Action OnTimer;
    private readonly Action _onCancel;

    private long _timerId;
    private TimerScheduler _timerScheduler;
    private FCancellationToken _cancellationToken;
    private FTask<bool> _task;

    public bool IsRented { get; set; }

    public TimerWaiter()
    {
        OnTimer = OnTimeout;
        _onCancel = OnCancel;
    }

    public FTask<bool> Start(TimerScheduler timerScheduler, long timerId, FCancellationToken cancellationToken)
    {
        var task = _task = FTask<bool>.Create();
        _timerId = timerId;
        _timerScheduler = timerScheduler;
        _cancellationToken = cancellationToken;
        cancellationToken.Add(_onCancel);
        return task;
    }

    private void OnTimeout()
    {
        Finish(true);
    }

    private void OnCancel()
    {
        // FCancellationToken 在 Cancel 执行期间无法移除委托：本对象可能已在同一次 Cancel 的续体里
        // 完成、归还并被另一次等待租走，所以必须确认当前持有的令牌确实已取消。
        if (_task == null || !_cancellationToken.IsCancel)
        {
            return;
        }

        // 移除失败说明调度器已关闭：按设计不再唤醒等待者。
        if (_timerScheduler.Remove(_timerId))
        {
            Finish(false);
        }
    }

    /// <summary>
    /// 清理令牌、归还对象池，最后完成任务。
    /// SetResult 会同步执行续体，续体可能立刻重新租到本对象，所以它必须是最后一步。
    /// </summary>
    private void Finish(bool result)
    {
        var task = _task;
        _task = null;
        _timerId = 0;
        _timerScheduler = null;
        _cancellationToken.Remove(_onCancel);
        _cancellationToken = null;
        ObjectPool<TimerWaiter>.Return(this);
        task.SetResult(result);
    }
}