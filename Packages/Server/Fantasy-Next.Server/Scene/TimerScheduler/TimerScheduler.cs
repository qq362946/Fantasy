using System.Diagnostics;
using Fantasy.Collections.List;
using Fantasy.Collections.Pooled;
using Fantasy.Helper;
using Fantasy.Tasks;
using Fantasy.Timer;

namespace Fantasy;

public sealed class TimerScheduler(Scene scene)
{
    private long _minTime;
    private long _idGenerator;
    private bool _isClosed;
    
    private readonly PooledQueue<long> _timeOutTime = new PooledQueue<long>();
    private readonly PooledQueue<long> _timeOutTimerIds = new PooledQueue<long>();
    private readonly PooledDictionary<long, TimerAction> _timerActions = new ();
    private readonly SortedOneToManyList<long, long> _timeId = new();
    
    private long GetId => ++_idGenerator;

    // 单调时钟（毫秒）：只增不减，不受系统时间被校正或手动修改的影响。
    // 只用于内部计时，不是从 1970 年起算的时间戳，不能和 TimeHelper.Now 混用。
    private static readonly long TicksPerMillisecond = Stopwatch.Frequency / 1000;
    private static long MonotonicNow => Stopwatch.GetTimestamp() / TicksPerMillisecond;

    /// <summary>
    /// 获取当前时刻的时钟快照，用于 OnceTillTimer / WaitTillAsync 中带 now 参数的重载。
    /// <para>
    /// 需要多个定时器在同一个 tillTime 到期并严格按注册顺序触发时：先取一次 Now，再把它传给每一次调用。
    /// 原因见 <see cref="TimerNow"/>。
    /// </para>
    /// </summary>
    public static TimerNow Now => new TimerNow(MonotonicNow, TimeHelper.Now);
    
    public void Update()
    {
        if (_isClosed || _timeId.Count == 0)
        {
            return;
        }
        
        var now = MonotonicNow;
        
        if (now < _minTime)
        { 
            return;
        }

        // 遍历时间ID列表，查找超时的计时器任务
        foreach (var (key, timerIds) in _timeId)
        {
            if (key > now)
            {
                _minTime = key;
                break;
            }
            
            _timeOutTime.Enqueue(key);
            
            for (var i = 0; i < timerIds.Count; ++i)
            {
                _timeOutTimerIds.Enqueue(timerIds[i]);
            }
        }

        // 处理超时的计时器任务
        while (_timeOutTime.TryDequeue(out var time))
        {
            _timeId.RemoveKey(time);
        }
        
        if (_timeId.Count == 0)
        {
            _minTime = long.MaxValue;
        }
        
        // 执行超时的计时器任务的回调操作
        while (_timeOutTimerIds.TryDequeue(out var timerId))
        {
            if (!_timerActions.Remove(timerId, out var timerAction))
            {
                continue;
            }

            try
            {
                // 根据计时器类型执行不同的操作
                switch (timerAction.TimerType)
                {
                    case TimerType.OnceWaitTimer:
                    {
                        timerAction.Completion.SetResult(true);
                        break;
                    }
                    case TimerType.OnceTimer:
                    {
                        timerAction.Callback();
                        break;
                    }
                    case TimerType.RepeatedTimer:
                    {
                        timerAction.StartTime = MonotonicNow;
                        AddTimer(in timerAction);
                        timerAction.Callback();
                        break;
                    }
                }
            }
            catch (Exception e)
            {
                Log.Error(e);
            }
        }
    }

    /// <summary>
    /// 异步等待指定时间。
    /// </summary>
    /// <param name="time">等待的时间长度。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>等待是否成功。</returns>
    public FTask<bool> WaitAsync(long time, FCancellationToken cancellationToken = null)
    {
        if (_isClosed)
        {
            return FTask<bool>.FromResult(false);
        }
        
        if (time <= 0)
        {
            return FTask<bool>.FromResult(true);
        }

        return Wait(MonotonicNow, time, cancellationToken);
    }

    /// <summary>
    /// 异步等待直到指定时间。
    /// </summary>
    /// <remarks>
    /// 每次调用都会重新读取时钟来换算 tillTime，多次传入同一个 tillTime 时到期时间可能相差 1 毫秒，
    /// 先后顺序不作保证。需要保证顺序时请使用带 now 参数的重载。
    /// </remarks>
    /// <param name="tillTime">等待的目标时间（绝对时间戳，毫秒）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>等待是否成功。</returns>
    public FTask<bool> WaitTillAsync(long tillTime, FCancellationToken cancellationToken = null)
    {
        return WaitTillAsync(Now, tillTime, cancellationToken);
    }

    /// <summary>
    /// 异步等待直到指定时间，使用调用方提供的时钟快照来换算 tillTime。
    /// </summary>
    /// <remarks>
    /// 为什么需要 now：tillTime 是墙上时钟的绝对时间戳，而内部用单调时钟计时，两个时钟的毫秒边界不同步。
    /// 不带 now 的重载每次调用各读一次时钟，同一个 tillTime 可能算出相差 1 毫秒的到期时间。
    /// 把同一个 <see cref="Now"/> 快照传给多次调用，相同的 tillTime 就一定在同一时刻到期，并按调用顺序完成。
    /// </remarks>
    /// <param name="now">通过 <see cref="Now"/> 取得的时钟快照，同一批调用应传入同一个值。</param>
    /// <param name="tillTime">等待的目标时间（绝对时间戳，毫秒）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>等待是否成功。</returns>
    public FTask<bool> WaitTillAsync(TimerNow now, long tillTime, FCancellationToken cancellationToken = null)
    {
        if (_isClosed)
        {
            return FTask<bool>.FromResult(false);
        }
        
        // tillTime 是绝对时间：换算成还要等多久，之后按单调时钟计时。
        var time = tillTime - now.Wall;

        if (time <= 0)
        {
            return FTask<bool>.FromResult(true);
        }

        return Wait(now.Monotonic, time, cancellationToken);
    }

    private FTask<bool> Wait(long now, long time, FCancellationToken cancellationToken)
    {
        var timerId = GetId;

        if (cancellationToken == null)
        {
            // 没有令牌就没有任何清理工作，直接把任务交给调用方，到期时由 Update 完成它。
            var tcs = FTask<bool>.Create();
            AddTimer(new TimerAction(timerId, TimerType.OnceWaitTimer, now, time, null, tcs));
            return tcs;
        }

        if (cancellationToken.IsCancel)
        {
            return FTask<bool>.FromResult(false);
        }

        // 有令牌：到期和取消都由池化的 TimerWaiter 处理，它的两个委托是复用的，不产生闭包。
        var waiter = ObjectPool<TimerWaiter>.Rent();
        AddTimer(new TimerAction(timerId, TimerType.OnceTimer, now, time, waiter.OnTimer, null));
        return waiter.Start(this, timerId, cancellationToken);
    }
    
    /// <summary>
    /// 创建一个只执行一次的计时器，直到指定时间
    /// </summary>
    /// <param name="time">计时器执行的目标时间。</param>
    /// <param name="action">计时器回调方法。</param>
    /// <returns></returns>
    public long OnceTimer(long time, Action action)
    {
        var now = MonotonicNow;
        var timerId = GetId;
        var timerAction = new TimerAction(timerId, TimerType.OnceTimer, now, time, action, null);
        AddTimer(in timerAction);
        return timerId;
    }
    
    /// <summary>
    /// 创建一个只执行一次的计时器，直到指定时间。
    /// </summary>
    /// <remarks>
    /// 每次调用都会重新读取时钟来换算 tillTime，多次传入同一个 tillTime 时到期时间可能相差 1 毫秒，
    /// 触发顺序不作保证。需要保证顺序时请使用带 now 参数的重载。
    /// </remarks>
    /// <param name="tillTime">计时器执行的目标时间（绝对时间戳，毫秒）。</param>
    /// <param name="action">计时器回调方法。</param>
    /// <returns>计时器的 ID。</returns>
    public long OnceTillTimer(long tillTime, Action action)
    {
        return OnceTillTimer(Now, tillTime, action);
    }

    /// <summary>
    /// 创建一个只执行一次的计时器，直到指定时间，使用调用方提供的时钟快照来换算 tillTime。
    /// </summary>
    /// <remarks>
    /// 为什么需要 now：tillTime 是墙上时钟的绝对时间戳，而内部用单调时钟计时，两个时钟的毫秒边界不同步。
    /// 不带 now 的重载每次调用各读一次时钟，同一个 tillTime 可能算出相差 1 毫秒的到期时间，后注册的可能先触发。
    /// 把同一个 <see cref="Now"/> 快照传给多次调用，相同的 tillTime 就一定在同一时刻到期，并严格按注册顺序触发。
    /// </remarks>
    /// <param name="now">通过 <see cref="Now"/> 取得的时钟快照，同一批调用应传入同一个值。</param>
    /// <param name="tillTime">计时器执行的目标时间（绝对时间戳，毫秒）。</param>
    /// <param name="action">计时器回调方法。</param>
    /// <returns>计时器的 ID。</returns>
    public long OnceTillTimer(TimerNow now, long tillTime, Action action)
    {
        if (tillTime < now.Wall)
        {
            throw new ArgumentException($"new once time too small tillTime:{tillTime} Now:{now.Wall}");
        }

        // tillTime 是绝对时间：换算成还要等多久，之后按单调时钟计时。
        var timerId = GetId;
        var timerAction = new TimerAction(timerId, TimerType.OnceTimer, now.Monotonic, tillTime - now.Wall, action, null);
        AddTimer(in timerAction);
        return timerId;
    }
    
    /// <summary>
    /// 创建一个只执行一次的计时器，用于发布指定类型的事件。
    /// </summary>
    /// <typeparam name="T">事件类型。</typeparam>
    /// <param name="time">计时器执行的延迟时间。</param>
    /// <param name="timerHandlerType">事件处理器类型。</param>
    /// <returns>计时器的 ID。</returns>
    public long OnceTimer<T>(long time, T timerHandlerType) where T : struct
    {
        return OnceTimer(time, ObjectPool<TimerEvent<T>>.Rent().Initialize(scene, timerHandlerType).OnOnce);
    }
    
    /// <summary>
    /// 创建一个只执行一次的计时器，直到指定时间，用于发布指定类型的事件。
    /// </summary>
    /// <typeparam name="T">事件类型。</typeparam>
    /// <param name="tillTime">计时器执行的目标时间。</param>
    /// <param name="timerHandlerType">事件处理器类型。</param>
    /// <returns>计时器的 ID。</returns>
    public long OnceTillTimer<T>(long tillTime, T timerHandlerType) where T : struct
    {
        return OnceTillTimer(Now, tillTime, timerHandlerType);
    }

    /// <summary>
    /// 创建一个只执行一次的计时器，直到指定时间，用于发布指定类型的事件，使用调用方提供的时钟快照来换算 tillTime。
    /// </summary>
    /// <remarks>
    /// 把同一个 <see cref="Now"/> 快照传给多次调用，相同的 tillTime 就一定在同一时刻到期，并严格按注册顺序触发。
    /// 原因见 <see cref="OnceTillTimer(TimerNow, long, Action)"/>。
    /// </remarks>
    /// <typeparam name="T">事件类型。</typeparam>
    /// <param name="now">通过 <see cref="Now"/> 取得的时钟快照，同一批调用应传入同一个值。</param>
    /// <param name="tillTime">计时器执行的目标时间（绝对时间戳，毫秒）。</param>
    /// <param name="timerHandlerType">事件处理器类型。</param>
    /// <returns>计时器的 ID。</returns>
    public long OnceTillTimer<T>(TimerNow now, long tillTime, T timerHandlerType) where T : struct
    {
        return OnceTillTimer(now, tillTime, ObjectPool<TimerEvent<T>>.Rent().Initialize(scene, timerHandlerType).OnOnce);
    }
    
    /// <summary>
    /// 创建一个重复执行的计时器。
    /// </summary>
    /// <param name="time">计时器重复间隔的时间。</param>
    /// <param name="action">计时器回调方法。</param>
    /// <returns>计时器的 ID。</returns>
    public long RepeatedTimer(long time, Action action)
    {
        if (time < 0)
        {
            throw new ArgumentException($"time too small: {time}");
        }

        return RepeatedTimerInner(time, action);
    }
    
    /// <summary>
    /// 创建一个重复执行的计时器，用于发布指定类型的事件。
    /// </summary>
    /// <typeparam name="T">事件类型。</typeparam>
    /// <param name="time">计时器重复间隔的时间。</param>
    /// <param name="timerHandlerType">事件处理器类型。</param>
    /// <returns>计时器的 ID。</returns>
    public long RepeatedTimer<T>(long time, T timerHandlerType) where T : struct
    {
        return RepeatedTimer(time, ObjectPool<TimerEvent<T>>.Rent().Initialize(scene, timerHandlerType).OnRepeated);
    }
    
    private long RepeatedTimerInner(long time, Action action)
    {
        var now = MonotonicNow;
        var timerId = GetId;
        var timerAction = new TimerAction(timerId, TimerType.RepeatedTimer, now, time, action, null);
        AddTimer(in timerAction);
        return timerId;
    }

    private void AddTimer(in TimerAction timer)
    {
        ObjectDisposedException.ThrowIf(_isClosed, this);
        
        var tillTime = timer.StartTime + timer.TriggerTime;
        _timeId.Add(tillTime, timer.TimerId);
        _timerActions.Add(timer.TimerId, timer);
        
        if (tillTime < _minTime)
        {
            _minTime = tillTime;
        }
    }
    
    /// <summary>
    /// 移除指定 ID 的计时器。
    /// </summary>
    /// <param name="timerId"></param>
    /// <returns></returns>
    public bool Remove(ref long timerId)
    {
        var id = timerId;
        timerId = 0;
        return Remove(id);
    }

    public bool Remove(long timerId)
    {
        if (_isClosed || timerId == 0 || !_timerActions.Remove(timerId, out var timerAction))
        {
            return false;
        }
        
        if (_timeId.TryGetValue(timerAction.StartTime + timerAction.TriggerTime, out var timerIds))
        {
            timerIds.Remove(timerId);
        }

        // 泛型重载用的池化事件对象：定时器被移除后不会再触发，在这里归还。
        if (timerAction.Callback?.Target is ITimerEvent timerEvent)
        {
            timerEvent.Recycle();
        }
        
        return true;
    }
    
    internal void Close()
    {
        if (_isClosed)
        {
            return;
        }

        _isClosed = true;

        _timeOutTime.Dispose();
        _timeOutTimerIds.Dispose();
        _timeId.Dispose();
        _timerActions.Dispose();
    }
}