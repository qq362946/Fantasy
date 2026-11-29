using Fantasy.Tasks;

namespace Fantasy;

public sealed class CoroutineLockScheduler(Scene scene)
{
    private readonly Dictionary<long, CoroutineLock> _coroutineLocks = new ();

    internal bool IsClosed { get; private set; }
    
    public FTask<WaitCoroutineLock> Wait(long lockDuty, long waitForId, string tag = null, int time = 30000)
    {
        ObjectDisposedException.ThrowIf(IsClosed, this);
        
        if (!_coroutineLocks.TryGetValue(lockDuty, out var coroutineLock))
        {
            coroutineLock = CoroutineLock.Create(scene, lockDuty);
            _coroutineLocks.Add(lockDuty, coroutineLock);
        }
        
        return coroutineLock.Wait(waitForId, tag, time);
    }

    public void Release(long lockDuty, long waitForId)
    {
        if (!_coroutineLocks.TryGetValue(lockDuty, out var coroutineLock))
        {
            return;
        }

        coroutineLock.Release(waitForId);
    }
    
    internal void Remove(CoroutineLock coroutineLock)
    {
        if (_coroutineLocks.TryGetValue(coroutineLock.LockDuty, out var current)
            && ReferenceEquals(current, coroutineLock))
        {
            _coroutineLocks.Remove(coroutineLock.LockDuty);
        }
    }
    
    internal void Close() => IsClosed = true;
}