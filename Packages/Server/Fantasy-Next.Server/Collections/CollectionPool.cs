using Fantasy.Collections.List;
using Fantasy.Collections.Pooled;

namespace Fantasy.Collections;

public readonly struct CollectionObject<T>(T value) : IDisposable where T : class, IDisposable, IObjectPool, new()
{
    void IDisposable.Dispose()
    {
        value.Dispose();
        ObjectPool<T>.Return(value);
    }
}

public partial class CollectionPool<TCollection> where TCollection : class, IDisposable, IObjectPool, new()
{
    public static TCollection Rent()
    {
        return ObjectPool<TCollection>.Rent();
    }

    public static CollectionObject<TCollection> Rent(out TCollection collection)
    {
        collection = ObjectPool<TCollection>.Rent();
        return new CollectionObject<TCollection>(collection);
    }

    public static void Return(TCollection collection)
    {
        ObjectPool<TCollection>.Return(collection);
    }
}

public sealed class ListPool<T> : CollectionPool<PooledList<T>> { }
public sealed class HashSetPool<T> : CollectionPool<PooledSet<T>> { }
public sealed class StackPool<T> : CollectionPool<PooledStack<T>> { }
public sealed class QueuePool<T> : CollectionPool<PooledQueue<T>> { }
public sealed class MemoryPool<T> : CollectionPool<PooledMemory<T>> { }
public sealed class DictionaryPool<TKey, TValue> : CollectionPool<PooledDictionary<TKey, TValue>> { }
public sealed class OneToManyListPool<TKey, TValue>: CollectionPool<OneToManyList<TKey, TValue>> { }
public sealed class SortedOneToManyListPool<TKey, TValue>: CollectionPool<SortedOneToManyList<TKey, TValue>> { }