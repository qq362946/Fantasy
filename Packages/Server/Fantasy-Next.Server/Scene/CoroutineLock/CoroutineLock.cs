using Fantasy.Tasks;
// ReSharper disable PossibleNullReferenceException

namespace Fantasy;

public sealed class CoroutineLock : IObjectPool, IDisposable
{
    public Scene Scene { get; private set; }
    public long LockDuty { get; private set; }
    public bool IsRented { get; set; } 
    
    internal readonly Dictionary<long, CoroutineLockLinked> Locks = new ();
    
    internal bool IsClosed => Scene == null || Scene.CoroutineLockScheduler.IsClosed;

    public static CoroutineLock Create(Scene scene, long lockDuty)
    {
        var coroutineLock = ObjectPool<CoroutineLock>.Rent();
        coroutineLock.Scene = scene;
        coroutineLock.LockDuty = lockDuty;
        return coroutineLock;
    }

    public FTask<WaitCoroutineLock> Wait(long waitForId, string tag = null, int timeOut = 30000)
    {
        if (Scene.CoroutineLockScheduler.IsClosed)
        {
            return Failed(new ObjectDisposedException(typeof(CoroutineLockScheduler).FullName));
        }
        
        if (timeOut <= 0)
        {
            return Failed(new TimeoutException($"Coroutine lock {waitForId} timed out after {timeOut} ms. Tag: {tag}"));
        }

        if (!Locks.TryGetValue(waitForId, out var coroutineLockLinked))
        {
            coroutineLockLinked = CoroutineLockLinked.Create(waitForId, this);
            Locks.Add(waitForId, coroutineLockLinked);
            return FTask<WaitCoroutineLock>.FromResult(WaitCoroutineLock.CreateFirst(this, coroutineLockLinked, tag));
        }

        return WaitCoroutineLock.CreateLast(this, coroutineLockLinked, tag, in timeOut).WaitTask;
    }

    private static FTask<WaitCoroutineLock> Failed(Exception exception)
    {
        var task = FTask<WaitCoroutineLock>.Create();
        task.SetException(exception);
        return task;
    }

    public void Release(long waitForId)
    {
        if (!Locks.TryGetValue(waitForId, out var coroutineLockLinked))
        {
            return;
        }

        coroutineLockLinked.Release();
    }

    public void Dispose()
    {
        if (Locks.Count != 0)
        {
            throw new InvalidOperationException(
                $"Cannot dispose coroutine lock {LockDuty} while it is in use.");
        }
        
        Scene.CoroutineLockScheduler.Remove(this);
        
        Scene = null;
        LockDuty = 0;

        ObjectPool<CoroutineLock>.Return(this);
    }
}
