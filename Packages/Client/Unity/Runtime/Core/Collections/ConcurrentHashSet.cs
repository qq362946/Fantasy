using System.Collections.Generic;
using System.Linq;
using System.Collections;
using System.Collections.Concurrent;

namespace Fantasy.Collections
{
    /// <summary>
    /// 线程安全的哈希Set
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public sealed class ConcurrentHashSet<T> : IEnumerable<T> where T : notnull
    {
        private readonly ConcurrentDictionary<T, byte> _dict;
    
        public ConcurrentHashSet()
        {
            _dict = new ConcurrentDictionary<T, byte>();
        }
    
        public ConcurrentHashSet(IEqualityComparer<T> comparer)
        {
            _dict = new ConcurrentDictionary<T, byte>(comparer);
        }
    
        public bool TryAdd(T item) => _dict.TryAdd(item, 0);
    
        public bool TryRemove(T item) => _dict.TryRemove(item, out _);
    
        public bool Remove(T item) => _dict.TryRemove(item, out _);
    
        public bool Contains(T item) => _dict.ContainsKey(item);
    
        public int Count => _dict.Count;
    
        public void Clear() => _dict.Clear();
    
        public T[] ToArray() => _dict.Keys.ToArray();
    
        public IEnumerator<T> GetEnumerator()
        {
            foreach (var pair in _dict)
            {
                yield return pair.Key;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
