using System;
using System.Collections.Generic;

namespace Fantasy
{
    /// <summary>
    /// 标记支持通过 RuntimeTypePool 租借和归还的对象。
    /// </summary>
    /// <remarks>
    /// 租借状态沿用 IPool.IsRented，不需要另外保存一份。
    /// 实现类应让新对象的租借状态默认为 false，并避免将该运行时状态序列化。
    /// </remarks>
    public interface IObjectRuntimeTypePool : IObjectPool { }
    
    /// <summary>
    /// 按具体类型租借、按对象实际类型归还的线程本地对象池。
    /// </summary>
    /// <remarks>
    /// 每个物理线程独立维护缓存；同一线程的不同 Scene、组件共享这份缓存。
    /// 对象归还到执行 Return 的线程，不要求与租借线程相同。
    /// 线程隔离仅针对池容器；调用方仍须确保同一个对象不会被并发使用或归还。
    /// 本池只管理缓存和租借状态，不负责重置业务字段或释放对象持有的资源。
    /// </remarks>
    public static class ObjectRuntimeTypePool
    {
        /// <summary>
        /// 当前线程的类型索引：每个实际类型对应一个后进先出的缓存栈。
        /// </summary>
        // 延迟到线程访问时初始化，不能通过静态字段初始化器为所有线程创建实例。
        [ThreadStatic]
        private static Dictionary<RuntimeTypeHandle, Stack<IObjectRuntimeTypePool>> _items;

        /// <summary>
        /// 每个线程、每种实际类型最多保留的空闲对象数量，不限制租出的对象数量。
        /// </summary>
        private const int MaxPoolSize = 8192;

        /// <summary>
        /// 租借 T 类型的对象，池为空时创建新对象。
        /// </summary>
        /// <typeparam name="T">实现 IRuntimeTypePool 且具有公共无参构造函数的具体引用类型。</typeparam>
        /// <returns>租借状态已设为 true 的对象。</returns>
        /// <remarks>
        /// 返回的对象不一定是新实例，使用前应按业务需要重新初始化。
        /// </remarks>
        public static T Rent<T>() where T : class, IObjectRuntimeTypePool, new()
        {
            var pools = _items ??= new Dictionary<RuntimeTypeHandle, Stack<IObjectRuntimeTypePool>>();
            // typeof(T) 确定租借类型；仍需一次字典查找，命中后优先复用最近归还的实例。
            // Return 按实际类型分栈，因此此处取出的对象可以转换为 T。
            var instance = pools.TryGetValue(typeof(T).TypeHandle, out var items) && items.TryPop(out var item)
                ? (T)item
                : new T();
            instance.IsRented = true;
            return instance;
        }

        /// <summary>
        /// 将对象归还到当前线程的对应类型缓存，缓存已满时不再保留该对象。
        /// </summary>
        /// <param name="item">本池租出的对象；为 null 或租借状态为 false 时忽略。</param>
        /// <remarks>
        /// 归还前须完成业务状态清理，IsRented 由池管理；归还后不可继续使用该引用。
        /// IsRented 只能拦截当前未租出的对象，不能验证来源或识别旧租约，检查也不是并发原子操作。
        /// </remarks>
        public static void Return(IObjectRuntimeTypePool item)
        {
            if (item == null || !item.IsRented)
            {
                return;
            }

            // 无论缓存是否已满，本次租借都已结束。
            item.IsRented = false;

            var pools = _items ??= new Dictionary<RuntimeTypeHandle, Stack<IObjectRuntimeTypePool>>();
            // 调用方即使只持有基类或接口引用，也会归还到实际派生类型的缓存。
            var typeHandle = item.GetType().TypeHandle;

            if (!pools.TryGetValue(typeHandle, out var items))
            {
                // 初始容量较小，按需扩容；16 是初始容量，MaxPoolSize 才是缓存上限。
                items = new Stack<IObjectRuntimeTypePool>(16);
                pools.Add(typeHandle, items);
            }

            if (items.Count < MaxPoolSize)
            {
                items.Push(item);
            }
        }

        /// <summary>
        /// 清空当前线程的对象池。
        /// </summary>
        /// <remarks>
        /// 移除对所有缓存栈和空闲对象的引用，保留字典已经分配的容量。
        /// 不会调用对象的 Dispose，也不影响其他线程或尚未归还的对象。
        /// 清空后仍可继续租借；此前租出的对象也可以再次归还。
        /// </remarks>
        public static void Clear()
        {
            _items?.Clear();
        }
    }
}
