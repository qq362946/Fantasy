using System;
using System.Collections.Generic;
using System.IO;

namespace Fantasy.Stream
{

    /// <summary>
    /// 使用单个缓存栈的线程本地流池。
    /// </summary>
    /// <remarks>
    /// 每个线程最多缓存 1024 个空闲流；新流的初始容量为 512 字节，写入时按需扩容。
    /// 归还时清空有效数据，保留缓冲区容量供下次复用；消息长度限制由协议层检查。
    /// 同一个流不能并发使用，归还后不得继续访问；Clear 只清理当前线程的缓存。
    /// </remarks>
    public static class NetworkBufferPool
    {
        [ThreadStatic]
        private static Stack<NetworkPackStream> _items;

        private const int InitialCapacity = 512;
        private const int MaxPoolSize = 1024;

        /// <summary>
        /// 租借空流，设置用途和起始位置；写入超过当前容量时自动扩容。
        /// </summary>
        public static NetworkPackStream Rent(NetworkStreamSource source, int seekOffset = 0)
        {
            if (seekOffset < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(seekOffset));
            }

            var items = _items ??= new Stack<NetworkPackStream>(16);
            var instance = items.TryPop(out var item)
                ? item
                : new NetworkPackStream(source, InitialCapacity);

            instance.Source = source;
            instance.IsRented = true;
            instance.Seek(seekOffset, SeekOrigin.Begin);
            return instance;
        }

        /// <summary>
        /// 清空有效数据并归还到当前线程的栈，缓存已满时释放流。
        /// </summary>
        public static void Return(NetworkPackStream item)
        {
            if (item == null || !item.IsRented)
            {
                return;
            }

            item.IsRented = false;
            item.Source = NetworkStreamSource.None;
            if (!item.CanWrite)
            {
                return;
            }

            item.Reset();
            var items = _items ??= new Stack<NetworkPackStream>(16);
            if (items.Count < MaxPoolSize)
            {
                items.Push(item);
            }
            else
            {
                item.Dispose();
            }
        }

        /// <summary>
        /// 释放当前线程缓存的所有流，不影响尚未归还的流。
        /// </summary>
        public static void Clear()
        {
            var items = _items;
            _items = null;
            if (items == null)
            {
                return;
            }

            while (items.TryPop(out var item))
            {
                item.Dispose();
            }
        }
    }
}
