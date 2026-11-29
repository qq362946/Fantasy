using Fantasy.Tasks;

namespace Fantasy.EventAwaiter;

/// <summary>
/// 一次事件等待（池化对象）。
/// 自身就是等待队列的链表节点，并持有取消/超时两个复用的委托，
/// 所以一次 Wait 只需要租借这一个对象，不产生状态机、委托或列表分配。
/// </summary>
/// <typeparam name="T">事件类型，必须为值类型</typeparam>
internal sealed class EventAwaiterCallback<T> : IObjectPool where T : struct
{
    // 等待队列的侵入式双向链表指针，只由 EventAwaiterQueue<T> 读写
    internal EventAwaiterCallback<T> Prev;
    internal EventAwaiterCallback<T> Next;

    // 委托只在对象创建时分配一次，对象池复用时不再分配
    private readonly Action _onCancel;
    private readonly Action _onTimeout;

    private long _timerId;
    private TimerScheduler _timerScheduler;
    private FCancellationToken _cancellationToken;
    private FTask<EventAwaiterResult<T>> _task;
    // 所在的等待队列。为 null 表示已不在队列中：已被 Notify/Close 摘下，或已完成归还到池
    private EventAwaiterQueue<T> _queue;

    public bool IsRented { get; set; }

    public EventAwaiterCallback()
    {
        _onCancel = OnCancel;
        _onTimeout = OnTimeout;
    }

    /// <summary>
    /// 开始等待：加入队列，并按需注册取消令牌和超时定时器
    /// </summary>
    /// <param name="queue">事件类型对应的等待队列</param>
    /// <param name="cancellationToken">取消令牌，可为 null</param>
    /// <param name="timerScheduler">定时器调度器，不需要超时时为 null</param>
    /// <param name="timeoutMs">超时时间（毫秒）</param>
    public FTask<EventAwaiterResult<T>> Start(EventAwaiterQueue<T> queue, FCancellationToken cancellationToken, TimerScheduler timerScheduler, int timeoutMs)
    {
        var task = _task = FTask<EventAwaiterResult<T>>.Create();
        _queue = queue;
        queue.Add(this);

        if (cancellationToken != null)
        {
            _cancellationToken = cancellationToken;
            cancellationToken.Add(_onCancel);
        }

        if (timerScheduler != null)
        {
            _timerScheduler = timerScheduler;
            _timerId = timerScheduler.OnceTimer(timeoutMs, _onTimeout);
        }

        return task;
    }

    /// <summary>
    /// 被 Notify/Close 从队列摘下。
    /// 摘下后取消和超时都会被忽略，且在 Finish 之前本对象不可能被归还到对象池。
    /// </summary>
    public void Detach()
    {
        _queue = null;
    }

    /// <summary>
    /// 清理取消令牌和定时器、归还对象池，最后完成任务。
    /// SetResult 会同步执行续体，续体可能立刻重新租到本对象，所以它必须是最后一步。
    /// </summary>
    public void Finish(EventAwaiterResult<T> result)
    {
        var task = _task;
        _task = null;
        _queue = null;

        if (_cancellationToken != null)
        {
            _cancellationToken.Remove(_onCancel);
            _cancellationToken = null;
        }

        if (_timerScheduler != null)
        {
            if (_timerId != 0)
            {
                _timerScheduler.Remove(ref _timerId);
            }

            _timerScheduler = null;
        }

        ObjectPool<EventAwaiterCallback<T>>.Return(this);
        task.SetResult(result);
    }

    private void OnCancel()
    {
        // FCancellationToken 在 Cancel 执行期间无法移除委托：本对象可能已在同一次 Cancel 的续体里
        // 完成、归还并被另一次等待租走，所以必须确认当前持有的令牌确实已取消。
        if (_queue == null || !_cancellationToken.IsCancel)
        {
            return;
        }

        _queue.Remove(this);
        Finish(EventAwaiterResult<T>.CreateCancelResult());
    }

    private void OnTimeout()
    {
        // 定时器触发前已被 TimerScheduler 移除，这里只需清零
        _timerId = 0;

        if (_queue == null)
        {
            return;
        }

        _queue.Remove(this);
        Finish(EventAwaiterResult<T>.CreateTimeoutResult());
    }
}
