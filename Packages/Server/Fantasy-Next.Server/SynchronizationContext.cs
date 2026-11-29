// ReSharper disable PossibleNullReferenceException
namespace Fantasy;

/// <summary>
/// Fantasy同步上下文
/// </summary>
public sealed class SynchronizationContext : System.Threading.SynchronizationContext
{
    private bool _waiting;
    
    private readonly object _wakeLock = new();
    private SpinLock _queueLock = new(enableThreadOwnerTracking: false);
    
    private readonly Queue<(SendOrPostCallback Callback, object State)> _queue = new();
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    
    internal Task Closed => _closed.Task;
    private bool IsClosed => _closed.Task.IsCompleted;
    
    /// <summary>
    /// 在当前线程运行异步入口并处理其上下文队列，任务结束后永久关闭上下文。
    /// </summary>
    internal static void Run(Func<Task> action) => new SynchronizationContext().RunOnCurrentThread(action);

    /// <summary>
    /// 在当前线程运行支持取消的异步入口。外部通过 CancellationTokenSource.Cancel 请求停止。
    /// </summary>
    internal static void Run(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();
        Run(() => action(cancellationToken));
    }

    /// <summary>
    /// Scene 主循环里，每次 Scene.Update 之后最多连续处理多少个队列回调。
    /// </summary>
    /// <remarks>
    /// Scene.Update 要读两次时钟来检查定时器和 RPC 超时，比出队一个回调本身还贵。
    /// 每个回调前都更新一次，回调密集时大部分时间会花在"检查有没有定时器到期"上，所以改成一批更新一次。
    /// 代价是到期的定时器最多会被这一批回调耽搁；批量不能太大，否则一批慢回调会把定时器拖得很晚。
    /// </remarks>
    private const int MaxCallbacksPerUpdate = 16;

    /// <summary>
    /// 在当前线程运行已完成初始化的 Scene，每轮先更新 Scene，再处理至多 <see cref="MaxCallbacksPerUpdate"/> 个队列回调。
    /// </summary>
    /// <param name="scene">已完成系统初始化、由当前线程驱动的 Scene。</param>
    /// <remarks>
    /// 队列为空时等待消息或超时，超时后继续更新 Scene；不保证固定更新频率。
    /// </remarks>
    internal void Run(Scene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        
        if (IsClosed)
        {
            return;
        }

        var task = _closed.Task;
        var previousContext = Current;
        SetSynchronizationContext(this);

        try
        {
            while (!task.IsCompleted)
            {
                try
                {
                    scene.Update();
                }
                catch (Exception e)
                {
                    Log.Error(e);
                }
                
                if (task.IsCompleted)
                {
                    break;
                }

                var processed = 0;
                
                while (processed < MaxCallbacksPerUpdate && TryDequeue(out var work))
                {
                    processed++;

                    try
                    {
                        work.Callback(work.State);
                    }
                    catch (Exception e)
                    {
                        Log.Error(e);
                    }
                }

                if (processed == 0)
                {
                    WaitForWork(task, 1);
                }
            }
        }
        finally
        {
            Close();
            SetSynchronizationContext(previousContext);
        }
    }

    private void RunOnCurrentThread(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (IsClosed)
        {
            return;
        }

        var previousContext = Current;
        SetSynchronizationContext(this);

        try
        {
            var task = action();
            if (!task.IsCompleted)
            {
                var lifetime = task;
                
                if (!ReferenceEquals(task, _closed.Task))
                {
                    // 异步入口可在外部完成；Scene 则直接由 Close 唤醒，无需额外通知。
                    lifetime = Task.WhenAny(task, _closed.Task);
                    lifetime.ConfigureAwait(false).GetAwaiter().UnsafeOnCompleted(WakeUp);
                }
                
                while (!lifetime.IsCompleted)
                {
                    if (TryDequeue(out var work))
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
                    else
                    {
                        WaitForWork(lifetime);
                    }
                }
            }

            if (!task.IsCompleted)
            {
                throw new OperationCanceledException(
                    "The context was closed before its entry task completed. Finish cleanup before calling Close.");
            }

            // 完成后再取结果，既传播异常，也避免阻塞队列造成死锁。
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
    internal void Close()
    {
        var taken = false;
        
        try
        {
            _queueLock.Enter(ref taken);
            
            if (IsClosed)
            {
                return;
            }
            
            _queue.Clear();
            _queue.TrimExcess();
            _waiting = false;
            // 异步延续避免在持有队列锁时进入唤醒逻辑。
            _closed.SetResult();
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

    private void WaitForWork(Task task, int millisecondsTimeout = Timeout.Infinite)
    {
        lock (_wakeLock)
        {
            var taken = false;
            bool wait;
            try
            {
                _queueLock.Enter(ref taken);
                wait = _queue.Count == 0 && !task.IsCompleted;
                _waiting = wait;
            }
            finally
            {
                if (taken)
                {
                    _queueLock.Exit(useMemoryBarrier: false);
                }
            }
            
            if (wait)
            {
                Monitor.Wait(_wakeLock, millisecondsTimeout);
            }
        }
    }

    private void WakeUp()
    {
        lock (_wakeLock)
        {
            Monitor.Pulse(_wakeLock);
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
                _queueLock.Exit(useMemoryBarrier: false);
            }
        }
    }

    /// <summary>
    /// 投递一个逻辑到当前上下文；不检查关闭状态，关闭后的投递仍会入队，但不会执行。
    /// </summary>
    public override void Post(SendOrPostCallback callback, object state)
    {
        ArgumentNullException.ThrowIfNull(callback);
        
        var taken = false;
        bool wake;
        
        try
        {
            _queueLock.Enter(ref taken);
            
            _queue.Enqueue((callback, state));
            wake = _waiting;
            _waiting = false; // 一批消息只由第一个发送方负责通知。
        }
        finally
        {
            if (taken)
            {
                _queueLock.Exit(useMemoryBarrier: false);
            }
        }

        // 先释放队列锁，再获取唤醒锁，避免与 WaitForWork 的锁顺序相反而死锁。
        if (wake)
        {
            WakeUp();
        }
    }

    /// <summary>
    /// 投递一个逻辑到当前上下文；关闭后的投递仍会入队，但不会执行。
    /// </summary>
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Post(static state => ((Action)state)(), action);
    }
}
