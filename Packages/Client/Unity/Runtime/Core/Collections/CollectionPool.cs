using Fantasy.Collections.List;
using Fantasy.Collections.Pooled;

namespace Fantasy.Collections
{
    public partial class CollectionPool<TCollection> where TCollection : class, IObjectPool, new()
    {
        public static TCollection Rent()
        {
            return ObjectPool<TCollection>.Rent();
        }

        public static PooledObject<TCollection> Rent(out TCollection collection)
        {
            return ObjectPool<TCollection>.Rent(out collection);
        }

        public static void Return(TCollection collection)
        {
            ObjectPool<TCollection>.Return(collection);
        }
    }

    public class ListPool<T> : CollectionPool<PooledList<T>> { }
    public class HashSetPool<T> : CollectionPool<PooledSet<T>> { }
    public class StackPool<T> : CollectionPool<PooledStack<T>> { }
    public class QueuePool<T> : CollectionPool<PooledQueue<T>> { }
    public class MemoryPool<T> : CollectionPool<PooledMemory<T>> { }
    public class DictionaryPool<TKey, TValue> : CollectionPool<PooledDictionary<TKey, TValue>> { }
    public sealed class OneToManyListPool<TKey, TValue>: CollectionPool<OneToManyList<TKey, TValue>> { }
    public sealed class SortedOneToManyListPool<TKey, TValue>: CollectionPool<SortedOneToManyList<TKey, TValue>> { }
}
