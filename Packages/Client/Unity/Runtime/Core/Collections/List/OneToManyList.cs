using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections;
using Fantasy.Collections.Pooled;

namespace Fantasy.Collections.List
{
    /// <summary>
    /// 基于字典实现的一对多映射列表，负责关联列表的租借与回收。
    /// </summary>
    /// <remarks>查询与遍历返回的列表由本集合管理，不得自行释放或归还；移除键或清空后不可继续使用。</remarks>
    /// <typeparam name="TKey">字典中键的类型。</typeparam>
    /// <typeparam name="TValue">列表中值的类型。</typeparam>
    public sealed class OneToManyList<TKey, TValue> : IReadOnlyDictionary<TKey, PooledList<TValue>>, IObjectPool, IDisposable
    {
        private readonly PooledDictionary<TKey, PooledList<TValue>> _dictionary = new();

        public bool IsRented { get; set; }
        public int Count => _dictionary.Count;
        public IEnumerable<TKey> Keys => _dictionary.Keys;
        public IEnumerable<PooledList<TValue>> Values => _dictionary.Values;
        public PooledList<TValue> this[TKey key] => _dictionary[key];

        public bool ContainsKey(TKey key) => _dictionary.ContainsKey(key);

        public bool TryGetValue(TKey key, out PooledList<TValue> value) => _dictionary.TryGetValue(key, out value);

        public PooledDictionary<TKey, PooledList<TValue>>.Enumerator GetEnumerator() => _dictionary.GetEnumerator();

        IEnumerator<KeyValuePair<TKey, PooledList<TValue>>> IEnumerable<KeyValuePair<TKey, PooledList<TValue>>>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    
        /// <summary>
        /// 判断列表中是否包含指定的键值对。
        /// </summary>
        /// <param name="key">要查找的键。</param>
        /// <param name="value">要查找的值。</param>
        /// <returns>如果键值对存在，则为 true；否则为 false。</returns>
        public bool Contains(TKey key, TValue value)
        {
            TryGetValue(key, out var list);
            return list != null && list.Contains(value);
        }
    
        /// <summary>
        /// 将指定值添加到给定键关联的列表中。
        /// </summary>
        /// <param name="key">要添加值的键。</param>
        /// <param name="value">要添加的值。</param>
        public void Add(TKey key, TValue value)
        {
            if (!TryGetValue(key, out var list))
            {
                list = ObjectPool<PooledList<TValue>>.Rent();
                list.Add(value);
                _dictionary.Add(key, list);
                return;
            }

            list.Add(value);
        }
    
        /// <summary>
        /// 获取指定键关联的列表中的第一个值。
        /// </summary>
        /// <param name="key">要查找值的键。</param>
        /// <returns>指定键关联的列表中的第一个值，如果列表为空则返回默认值。</returns>
        public TValue First(TKey key)
        {
            return !TryGetValue(key, out var list) ? default : list.FirstOrDefault();
        }
    
        /// <summary>
        /// 从指定键关联的列表中移除特定值。
        /// </summary>
        /// <param name="key">要移除值的键。</param>
        /// <param name="value">要移除的值。</param>
        public void RemoveValue(TKey key, TValue value)
        {
            if (!TryGetValue(key, out var list))
            {
                return;
            }

            list.Remove(value);

            if (list.Count == 0)
            {
                RemoveKey(key);
            }
        }
    
        /// <summary>
        /// 从字典中移除指定键以及关联的列表，并将列表进行回收。
        /// </summary>
        /// <param name="key">要移除的键。</param>
        public void RemoveKey(TKey key)
        {
            if (!TryGetValue(key, out var list))
            {
                return;
            }

            _dictionary.Remove(key);
            list.Dispose();
            ObjectPool<PooledList<TValue>>.Return(list);
        }
    
        public void Clear()
        {
            foreach (var item in _dictionary)
            {
                item.Value.Dispose();
                ObjectPool<PooledList<TValue>>.Return(item.Value);
            }
        
            _dictionary.Clear();
        }

        public void Dispose()
        {
            Clear();
            _dictionary.Dispose();
        }
    }
}
