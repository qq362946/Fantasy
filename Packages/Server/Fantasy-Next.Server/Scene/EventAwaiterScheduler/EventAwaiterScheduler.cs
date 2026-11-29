using Fantasy.EventAwaiter;
using Fantasy.Tasks;

namespace Fantasy;

public sealed class EventAwaiterScheduler(Scene scene)
{
    /// <summary>
    /// 标记当前是否已经关闭
    /// </summary>
    private bool _isClosed;

    /// <summary>
    /// 各事件类型的等待队列，下标为 EventAwaiterTypeId&lt;T&gt;.Value，队列创建后一直复用
    /// </summary>
    private IEventAwaiterQueue[] _queues = [];

    /// <summary>
    /// 等待指定类型的事件
    /// </summary>
    /// <param name="cancellationToken">取消令牌，用于提前取消等待</param>
    /// <typeparam name="T">事件类型，必须为值类型</typeparam>
    /// <returns>返回包含事件数据和状态的结果（Success/Cancel/Destroy）</returns>
    public FTask<EventAwaiterResult<T>> Wait<T>(FCancellationToken cancellationToken = null) where T : struct
    {
        return Start<T>(null, 0, cancellationToken);
    }

    /// <summary>
    /// 等待指定类型的事件，带超时控制
    /// </summary>
    /// <param name="timeout">超时时间（毫秒），必须大于 0</param>
    /// <param name="cancellationToken">取消令牌，用于提前取消等待</param>
    /// <typeparam name="T">事件类型，必须为值类型</typeparam>
    /// <returns>返回包含事件数据和状态的结果（Success/Timeout/Cancel/Destroy）</returns>
    /// <exception cref="ArgumentException">timeout 小于或等于 0 时抛出</exception>
    public FTask<EventAwaiterResult<T>> Wait<T>(int timeout, FCancellationToken cancellationToken = null) where T : struct
    {
        if (timeout <= 0)
        {
            throw new ArgumentException($"Timeout must be greater than 0, but got {timeout}", nameof(timeout));
        }

        return Start<T>(scene.TimerScheduler, timeout, cancellationToken);
    }

    private FTask<EventAwaiterResult<T>> Start<T>(TimerScheduler timerScheduler, int timeout, FCancellationToken cancellationToken) where T : struct
    {
        if (_isClosed)
        {
            return FTask<EventAwaiterResult<T>>.FromResult(EventAwaiterResult<T>.CreateDestroyResult());
        }

        if (cancellationToken?.IsCancel == true)
        {
            return FTask<EventAwaiterResult<T>>.FromResult(EventAwaiterResult<T>.CreateCancelResult());
        }

        var id = EventAwaiterTypeId<T>.Value;

        if (id >= _queues.Length)
        {
            Array.Resize(ref _queues, id + 1);
        }

        var queue = (EventAwaiterQueue<T>)_queues[id];

        if (queue == null)
        {
            _queues[id] = queue = new EventAwaiterQueue<T>();
        }
        
        return ObjectPool<EventAwaiterCallback<T>>.Rent().Start(queue, cancellationToken, timerScheduler, timeout);
    }

    /// <summary>
    /// 通知所有等待指定类型事件的回调，完成异步等待
    /// </summary>
    /// <param name="obj">事件数据</param>
    /// <typeparam name="T">事件类型，必须为值类型</typeparam>
    public void Notify<T>(T obj) where T : struct
    {
        var id = EventAwaiterTypeId<T>.Value;

        if (id < _queues.Length && _queues[id] is EventAwaiterQueue<T> queue)
        {
            queue.Complete(EventAwaiterResult<T>.CreateSuccessResult(obj));
        }
    }

    /// <summary>
    /// 关闭调度器：以 Destroy 结果唤醒所有等待者，之后的 Wait 直接返回 Destroy
    /// </summary>
    internal void Close()
    {
        if (_isClosed)
        {
            return;
        }

        // 先置位并清空：续体里重入的 Wait 直接返回 Destroy，重入的 Notify 找不到任何队列。
        _isClosed = true;
        var queues = _queues;
        _queues = [];

        foreach (var queue in queues)
        {
            queue?.Destroy();
        }
    }
}
