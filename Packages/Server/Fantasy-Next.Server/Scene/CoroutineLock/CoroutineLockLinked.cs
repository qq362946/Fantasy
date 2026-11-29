namespace Fantasy;

internal sealed class CoroutineLockLinked : LinkedList<WaitCoroutineLock>, IObjectPool, IDisposable
{
    private CoroutineLock _coroutineLock;
    public bool IsRented { get; set; }
    public long WaitForId { get; private set; }

    public static CoroutineLockLinked Create(long waitForId, CoroutineLock coroutineLock)
    {
        var coroutineLockLinked = ObjectPool<CoroutineLockLinked>.Rent();
        coroutineLockLinked.WaitForId = waitForId;
        coroutineLockLinked._coroutineLock = coroutineLock;
        return coroutineLockLinked;
    }

    public void Release()
    {
        First?.Value.Dispose();
    }

    public void ReleaseOwner(LinkedListNode<WaitCoroutineLock> node)
    {
        if (First == null || node != First)
        {
            throw new InvalidOperationException("Only the owner at the head of this list can release the lock.");
        }

        RemoveFirst();

        if (Count == 0)
        {
            _coroutineLock.Locks.Remove(WaitForId);
            Dispose();
            return;
        }

        if (!_coroutineLock.IsClosed)
        {
            First.Value.GrantLock();
        }
    }

    public void Dispose()
    {
        if (Count != 0)
        {
            throw new InvalidOperationException("Cannot dispose a coroutine lock list while it is in use.");
        }
        
        WaitForId = 0;
        _coroutineLock = null;

        ObjectPool<CoroutineLockLinked>.Return(this);
    }
}
