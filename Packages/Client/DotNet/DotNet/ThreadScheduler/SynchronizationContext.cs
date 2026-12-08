// ReSharper disable PossibleNullReferenceException
namespace Fantasy;

/// <summary>
/// Fantasy同步上下文
/// </summary>
public sealed class SynchronizationContext : System.Threading.SynchronizationContext
{
    private bool _waiting;
    private SemaphoreSlim _poolWake;
    
    private readonly object _wakeLock = new();
    private SpinLock _queueLock = new(enableThreadOwnerTracking: false);
    
    private readonly Queue<(SendOrPostCallback Callback, object State)> _queue = new();
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    
    public bool IsClosed => _closed.Task.IsCompleted;
    
    internal Task Closed => _closed.Task;
    
    internal Action OnDrained { private get; set; }

    /// <summary>
    /// 可选：在上下文线程上、每一轮循环开始时调用，用来执行到期的计时器。
    /// 返回值是空闲时最多睡多少毫秒（Timeout.Infinite 表示一直睡到有新工作）。只能在线程启动前设置。
    /// </summary>
    internal Func<int> OnTick { private get; set; }

    /// <summary>
    /// 在当前线程运行异步入口并处理其上下文队列，任务结束后永久关闭上下文。
    /// </summary>
    public void Run() => RunOnCurrentThread(() => _closed.Task);

    /// <summary>
    /// 在当前线程运行异步入口并处理其上下文队列，任务结束后永久关闭上下文。
    /// </summary>
    public static void Run(Func<Task> action) => new SynchronizationContext().RunOnCurrentThread(action);

    /// <summary>
    /// 在当前线程运行支持取消的异步入口。外部通过 CancellationTokenSource.Cancel 请求停止。
    /// </summary>
    public static void Run(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();
        Run(() => action(cancellationToken));
    }
    
    // 每个 Session 保留自己的串行队列。在没有消息时，异步等待消息或计时器到期。
    internal async Task RunOnThreadPoolAsync()
    {
        _poolWake = new SemaphoreSlim(0, 1);
        try
        {
            while (!IsClosed)
            {
                var timeout = RunBatch();
                if (timeout == 0)
                {
                    await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
                }
                else if (TryBeginWait(_closed.Task))
                {
                    await _poolWake.WaitAsync(timeout).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            var previous = Current;
            SetSynchronizationContext(this);
            try { FinishLoop(); }
            finally { SetSynchronizationContext(previous); }
        }
    }

    private int RunBatch()
    {
        var previous = Current;
        SetSynchronizationContext(this);
        try
        {
            // 连接上持续有消息时，定期把工作线程交还给其他连接。
            for (var i = 0; i < 64 && !IsClosed; i++)
            {
                var timeout = OnTick?.Invoke() ?? Timeout.Infinite;
                if (!TryDequeue(out var work))
                {
                    return timeout;
                }

                Execute(work);
            }
            return 0;
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }

    private void RunOnCurrentThread(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        var previousContext = Current;
        SetSynchronizationContext(this);

        try
        {
            Task task;
            
            try
            {
                task = action();
            }
            catch (Exception e)
            {
                // 入口同步抛异常时，也先跑完已入队的回调，再传播原异常。
                task = Task.FromException(e);
            }
            
            var lifetime = task;
            if (!task.IsCompleted && !ReferenceEquals(task, _closed.Task))
            {
                lifetime = Task.WhenAny(task, _closed.Task);
                lifetime.ConfigureAwait(false).GetAwaiter().UnsafeOnCompleted(WakeUp);
            }
            
            RunLoop(lifetime);
            
            if (!task.IsCompleted)
            {
                throw new OperationCanceledException("The context closed before its entry task completed.");
            }
            
            task.GetAwaiter().GetResult();
        }
        finally
        {
            Close();
            SetSynchronizationContext(previousContext);
        }
    }
    
    /// <summary>
    /// 永久关闭上下文。
    /// </summary>
    public void Close()
    {
        var taken = false;
        
        try
        {
            _queueLock.Enter(ref taken);
            
            if (!_closed.TrySetResult())
            {
                return;
            }
            
            _waiting = false;
        }
        finally
        {
            if (taken)
            {
                _queueLock.Exit(useMemoryBarrier: false);
            }
        }

        WakeUp();
    }

    private void RunLoop(Task task)
    {
        var onTick = OnTick;

        while (!task.IsCompleted)
        {
            var timeout = onTick?.Invoke() ?? Timeout.Infinite;

            if (TryDequeue(out var work))
            {
                Execute(work);
            }
            else if (timeout != 0)
            {
                WaitForWork(task, timeout);
            }
        }
        
        FinishLoop();
    }

    private void FinishLoop()
    {
        Close();
        while (TryDequeue(out var pending))
        {
            Execute(pending);
        }

        var onDrained = OnDrained;
        OnDrained = null;
        OnTick = null;
        onDrained?.Invoke();
    }

    private static void Execute((SendOrPostCallback Callback, object State) work)
    {
        try
        {
            work.Callback(work.State);
        }
        catch (Exception e)
        {
            Log.Error(e);
        }
    }

    private void WaitForWork(Task task, int timeout)
    {
        lock (_wakeLock)
        {
            if (TryBeginWait(task))
            {
                Monitor.Wait(_wakeLock, timeout);
            }
        }
    }

    private bool TryBeginWait(Task lifetime)
    {
        var taken = false;
        try
        {
            _queueLock.Enter(ref taken);
            _waiting = _queue.Count == 0 && !lifetime.IsCompleted;
            return _waiting;
        }
        finally
        {
            if (taken)
            {
                _queueLock.Exit(useMemoryBarrier: false);
            }
        }
    }

    private void WakeUp()
    {
        lock (_wakeLock)
        {
            if (_poolWake == null)
            {
                Monitor.Pulse(_wakeLock);
            }
            else if (_poolWake.CurrentCount == 0)
            {
                _poolWake.Release();
            }
        }
    }

    private bool TryDequeue(out (SendOrPostCallback Callback, object State) work)
    {
        var taken = false;
        
        try
        {
            _queueLock.Enter(ref taken);
            return _queue.TryDequeue(out work);
        }
        finally
        {
            if (taken)
            {
                _queueLock.Exit();
            }
        }
    }

    /// <summary>
    /// 投递一个逻辑到当前上下文；上下文关闭后拒绝新任务。
    /// </summary>
    public override void Post(SendOrPostCallback callback, object state)
    {
        TryPost(callback, state);
    }

    internal bool TryPost(SendOrPostCallback callback, object state)
    {
        ArgumentNullException.ThrowIfNull(callback);
        
        var taken = false;
        bool wake;

        try
        {
            _queueLock.Enter(ref taken);

            if (IsClosed)
            {
                return false;
            }

            _queue.Enqueue((callback, state));
            wake = _waiting;
            _waiting = false;   // 一批消息只由第一个发送方负责通知。
        }
        finally
        {
            if (taken)
            {
                _queueLock.Exit();
            }
        }
        
        // 先释放队列锁，再获取唤醒锁，避免与 WaitForWork 的锁顺序相反而死锁。
        if (wake)
        {
            WakeUp();
        }
        
        return true;
    }

    /// <summary>
    /// 投递一个逻辑到当前上下文；上下文关闭后拒绝新任务。
    /// </summary>
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Post(static state => ((Action)state)(), action);
    }
}
