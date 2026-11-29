using System;
using System.Runtime.CompilerServices;

namespace Fantasy
{
    /// <summary>
    /// 为对象池提供实例的租借状态。
    /// </summary>
    /// <remarks>
    /// 实现类应让新对象的租借状态默认为 false，并避免将该运行时状态序列化。
    /// 接口本身不负责初始化、清理业务字段或释放资源，这些操作由实现类或调用方完成。
    /// </remarks>
    public interface IObjectPool
    {
        /// <summary>
        /// 对象当前是否处于租借状态：租出时为 true，归还后为 false。
        /// </summary>
        /// <remarks>
        /// 由对象池在 Rent 和 Return 时维护，不表示对象当前存放在池中。
        /// 此标记不记录所属池或租借次数，也不提供并发访问保护。
        /// </remarks>
        bool IsRented { get; set; }
    }

    /// <summary>
    /// 按泛型参数 T 划分缓存的静态线程本地对象池。
    /// </summary>
    /// <typeparam name="T">实现 IPool 且具有公共无参构造函数的具体引用类型。</typeparam>
    /// <remarks>
    /// 每个物理线程、每个 T 都有独立的缓存栈；同一线程的不同 Scene、组件共享同一个 Pool&lt;T&gt;。
    /// 归还到执行 Return 的线程，不要求与租借线程相同；但租借和归还必须使用相同的泛型参数 T。
    /// 缓存不按对象的实际派生类型分组，例如 Pool&lt;Base&gt; 不会自动将派生对象归还到 Pool&lt;Derived&gt;。
    /// 线程隔离仅针对池容器；调用方仍须确保同一个对象不会被并发使用或归还。
    /// 本池只管理缓存和租借状态，不负责重置业务字段或释放对象持有的资源。
    /// </remarks>
    public static class ObjectPool<T> where T : class, IObjectPool, new()
    {
        /// <summary>
        /// 一个线程上的空闲对象栈：数组加计数，后进先出。
        /// </summary>
        private sealed class Cache
        {
            // 16 是初始容量，随后按需翻倍；MaxPoolSize 才是缓存上限。
            public T[] Items = new T[16];
            public int Count;
        }

        /// <summary>
        /// 当前线程、当前泛型参数 T 对应的后进先出缓存栈。
        /// </summary>
        // 延迟到线程访问时初始化，不能通过静态字段初始化器为所有线程创建实例。
        [ThreadStatic]
        private static Cache _cache;
    
        /// <summary>
        /// 每个线程、每个 Pool&lt;T&gt; 最多保留的空闲对象数量，不限制租出的对象数量。
        /// </summary>
        private const int MaxPoolSize = 8192;

        /// <summary>
        /// 租借一个对象，池为空时通过 T 的公共无参构造函数创建新对象。
        /// </summary>
        /// <returns>租借状态已设为 true 的对象。</returns>
        /// <remarks>
        /// 返回的对象不一定是新实例，使用前应按业务需要重新初始化。
        /// </remarks>
        public static T Rent()
        {
            // 直接访问当前 T 的缓存栈，无需字典查找；优先复用最近归还的实例。
            var instance = TryPop(_cache ??= new Cache()) ?? new T();
            instance.IsRented = true;
            return instance;
        }

        public static PooledObject<T> Rent(out T item) => new PooledObject<T>(item = Rent());

        /// <summary>
        /// 租借一个对象，池为空时才调用指定生成器。
        /// </summary>
        /// <param name="generator">返回非 null、未被其他调用方占用的对象实例的生成器。</param>
        /// <returns>租借状态已设为 true 的对象。</returns>
        /// <exception cref="ArgumentNullException">generator 为 null，即使池中已有可用对象也会抛出。</exception>
        /// <remarks>
        /// 生成器不是每次租借都会执行的初始化回调，池命中时不会调用它。
        /// 两个 Rent 重载共享同一个缓存栈，不同生成器也不会得到各自独立的池。
        /// 无论对象来自缓存还是生成器，调用方都应在租借后完成所需的业务初始化。
        /// </remarks>
        public static T Rent(Func<T> generator)
        {
            if (generator == null)
            {
                throw new ArgumentNullException(nameof(generator));
            }
            
            var instance = TryPop(_cache ??= new Cache()) ?? generator();
            instance.IsRented = true;
            return instance;
        }

        /// <summary>
        /// 将对象归还到当前线程的 Pool&lt;T&gt;，缓存已满时不再保留该对象。
        /// </summary>
        /// <param name="item">本池租出的对象；为 null 或租借状态为 false 时忽略。</param>
        /// <remarks>
        /// 归还前须完成业务状态清理，IsRented 由池管理；归还后不可继续使用该引用。
        /// IsRented 只能拦截当前未租出的对象，不能验证来源或识别旧租约，检查也不是并发原子操作。
        /// </remarks>
        public static void Return(T item)
        {
            if (item == null || !item.IsRented)
            {
                return;
            }
            
            // 无论缓存是否已满，本次租借都已结束。
            item.IsRented = false;
            
            var cache = _cache ??= new Cache();
            var count = cache.Count;
            var items = cache.Items;

            if ((uint)count < (uint)items.Length)
            {
                items[count] = item;
                cache.Count = count + 1;
            }
            else
            {
                Grow(cache, item);
            }
        }

        /// <summary>
        /// 弹出最近归还的对象；栈为空时返回 null。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static T TryPop(Cache cache)
        {
            var index = cache.Count - 1;
            var items = cache.Items;

            // 栈为空时 index 为 -1，转成无符号数后必然不小于数组长度。
            if ((uint)index >= (uint)items.Length)
            {
                return null;
            }

            var instance = items[index];
            // 不保留已租出对象的引用，避免它在池外被丢弃后仍然无法回收。
            items[index] = null;
            cache.Count = index;
            return instance;
        }

        /// <summary>
        /// 数组已满时扩容再放入；达到 MaxPoolSize 后不再保留。
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Grow(Cache cache, T item)
        {
            var count = cache.Count;

            if (count >= MaxPoolSize)
            {
                return;
            }

            Array.Resize(ref cache.Items, Math.Min(MaxPoolSize, count * 2));
            cache.Items[count] = item;
            cache.Count = count + 1;
        }

        /// <summary>
        /// 清空当前线程、当前泛型参数 T 对应的对象池。
        /// </summary>
        /// <remarks>
        /// 移除对所有空闲对象的引用，保留已经分配的底层数组容量。
        /// 不会调用对象的 Dispose，也不影响其他线程、其他 T 或尚未归还的对象。
        /// 清空后仍可继续租借；此前租出的对象也可以再次归还。
        /// </remarks>
        public static void Clear()
        {
            var cache = _cache;

            if (cache == null)
            {
                return;
            }

            Array.Clear(cache.Items, 0, cache.Count);
            cache.Count = 0;
        }
    }
}
