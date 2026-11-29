using Fantasy.Tasks;
// ReSharper disable PossibleNullReferenceException

namespace Fantasy;

public sealed class WaitCoroutineLock : IObjectPool, IDisposable
{
    private string _tag;
    private long _timerId;
    
    private CoroutineLock _coroutineLock;
    private FTask<WaitCoroutineLock> _task;
    private CoroutineLockLinked _coroutineLockLinked;
    private readonly LinkedListNode<WaitCoroutineLock> _node;
    // 超时和授予两个回调的委托在构造时创建一次，对象池复用时不再分配。
    private readonly Action _onTimeout;
    private readonly Action _onGrant;
    private WaitCoroutineLockState _state = WaitCoroutineLockState.Released;
    
    public bool IsRented { get; set; }
    internal FTask<WaitCoroutineLock> WaitTask => _task;

    public WaitCoroutineLock()
    {
        _node = new LinkedListNode<WaitCoroutineLock>(this);
        _onTimeout = Timeout;
        _onGrant = SetResult;
    }

    #region Create

    internal static WaitCoroutineLock CreateFirst(CoroutineLock coroutineLock, CoroutineLockLinked coroutineLockLinked, string tag)
    {
        var waitCoroutineLock = Create(coroutineLock, coroutineLockLinked, tag);
        
        waitCoroutineLock._state = WaitCoroutineLockState.Holding;
        coroutineLockLinked.AddFirst(waitCoroutineLock._node);
        
        return waitCoroutineLock;
    }

    internal static WaitCoroutineLock CreateLast(CoroutineLock coroutineLock, CoroutineLockLinked coroutineLockLinked, string tag, in int timeOut)
    {
        var waitCoroutineLock = Create(coroutineLock, coroutineLockLinked, tag);
        
        waitCoroutineLock._state = WaitCoroutineLockState.Waiting;
        waitCoroutineLock._task = FTask<WaitCoroutineLock>.Create();
        waitCoroutineLock._timerId = coroutineLock.Scene.TimerScheduler.OnceTimer(timeOut, waitCoroutineLock._onTimeout);
        
        coroutineLockLinked.AddLast(waitCoroutineLock._node);
        return waitCoroutineLock;
    }

    private static WaitCoroutineLock Create(CoroutineLock coroutineLock, CoroutineLockLinked coroutineLockLinked, string tag)
    {
        var waitCoroutineLock = ObjectPool<WaitCoroutineLock>.Rent();

        waitCoroutineLock._tag = tag;
        waitCoroutineLock._coroutineLock = coroutineLock;
        waitCoroutineLock._coroutineLockLinked = coroutineLockLinked;
        
        waitCoroutineLock._task = null;
        waitCoroutineLock._timerId = 0;
        waitCoroutineLock._state = WaitCoroutineLockState.Released;
        
        return waitCoroutineLock;
    }

    #endregion

    private void Timeout()
    {
        if (WaitCoroutineLockState.Waiting != _state || _coroutineLock.IsClosed)
        {
            return;
        }
        
        System.Diagnostics.Debug.Assert(
            _node.List == _coroutineLockLinked &&
            _node != _coroutineLockLinked.First &&
            _task != null);
        
        var exception = new TimeoutException(
            $"Coroutine lock wait timed out. " +
            $"LockDuty:{_coroutineLock.LockDuty} " +
            $"WaitForId:{_coroutineLockLinked.WaitForId} " +
            $"Tag:{_tag}");
        
        _state = WaitCoroutineLockState.Released;
        
        if (_timerId != 0)
        {
            _coroutineLock.Scene.TimerScheduler.Remove(ref _timerId);
        }
        
        _coroutineLockLinked.Remove(_node);
        
        var task = _task;
        _task = null;

        try
        {
            task.SetException(exception);
        }
        finally
        {
            Recycle();
        }
    }

    internal void GrantLock()
    {
        if (WaitCoroutineLockState.Waiting != _state || _task == null)
        {
            throw new InvalidOperationException("Only a waiting coroutine lock can be granted.");
        }
        
        _state = WaitCoroutineLockState.GrantPending;
        
        if (_timerId != 0)
        {
            _coroutineLock.Scene.TimerScheduler.Remove(ref _timerId);
        }
        
        _coroutineLock.Scene.Context.Post(_onGrant);
    }

    private void SetResult()
    {
        if (WaitCoroutineLockState.GrantPending != _state || _coroutineLock.IsClosed)
        {
            return;
        }
        
        var task = _task;
        _task = null;
        _state = WaitCoroutineLockState.Holding;
        
        task.SetResult(this);
    }

    private void Recycle()
    {
        System.Diagnostics.Debug.Assert(_node.List == null && _task == null && _timerId == 0);
        
        _tag = null;
        _coroutineLock = null;
        _coroutineLockLinked = null;
        
        ObjectPool<WaitCoroutineLock>.Return(this);
    }

    public void Dispose()
    {
        if (WaitCoroutineLockState.Released == _state)
        {
            return;
        }

        if (WaitCoroutineLockState.Holding != _state)
        {
            throw new InvalidOperationException("Only a holding coroutine lock can be released.");
        }
        
        _state = WaitCoroutineLockState.Released;
        
        if (_timerId != 0)
        {
            _coroutineLock.Scene.TimerScheduler.Remove(ref _timerId);
        }
        
        _coroutineLockLinked.ReleaseOwner(_node);
        Recycle();
    }
}
