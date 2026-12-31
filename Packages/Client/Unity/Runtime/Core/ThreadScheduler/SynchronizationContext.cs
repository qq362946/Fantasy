using System;
using System.Collections.Concurrent;
using System.Threading;
// ReSharper disable PossibleNullReferenceException
namespace Fantasy
{
    /// <summary>
    /// Fantasy同步上下文
    /// </summary>
    public sealed class SynchronizationContext : System.Threading.SynchronizationContext
    {
        // Socket 回调在线程池线程上 Post，主线程 Update 时取，所以要用线程安全的队列。
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object State)> _queue = new();
        
        /// <summary>等待执行的回调数量（Inspector 显示用）。</summary>
        public int Count => _queue.Count;

        public SynchronizationContext()
        {
            SetSynchronizationContext(this);
        }

        public void Update()
        {
            // 只执行本帧开始时已经在队列里的回调：回调里再 Post 的留到下一帧，避免一直清不空卡住这一帧。
            var count = _queue.Count;

            while (count-- > 0 && _queue.TryDequeue(out var work))
            {
                try
                {
                    work.Callback(work.State);
                }
                catch (Exception e)
                {
                    Log.Error(e);
                }
            }
        }
        
        public override void Post(SendOrPostCallback callback, object state)
        {
            if (callback == null)
            {
                throw new ArgumentNullException(nameof(callback));
            }
            
            if (_closed)
            {
                Forward(callback, state);
                return;
            }

            _queue.Enqueue((callback, state));

            // Socket 回调在线程池线程上 Post，可能和主线程的 Close 同时发生：入队后再看一次，已经关闭就把队列转走，不能留在里面。
            if (_closed)
            {
                Drain();
            }
        }

        // 关闭后接手回调的上下文（Client.Start 之前主线程原来的那个，通常是 Unity 的）；为 null 时用 .NET 默认的线程池。
        private volatile System.Threading.SynchronizationContext _fallback;
        private volatile bool _closed;

        /// <summary>
        /// 关闭：之后不会再有人调用 Update，所以把队列里剩下的、以及以后再 Post 进来的回调都转交给 fallback。
        /// Client.Start 之后主线程上所有的 await（包括和 Fantasy 无关的 Task.Delay、下载等）都记住了这个上下文，不转交的话它们永远不会继续。
        /// </summary>
        internal void Close(System.Threading.SynchronizationContext fallback)
        {
            _fallback = fallback;
            _closed = true;
            Drain();
        }

        private void Drain()
        {
            while (_queue.TryDequeue(out var work))
            {
                Forward(work.Callback, work.State);
            }
        }

        private void Forward(SendOrPostCallback callback, object state)
        {
            var fallback = _fallback;

            if (fallback != null)
            {
                fallback.Post(callback, state);
            }
            else
            {
                base.Post(callback, state);
            }
        }
        
        public void Post(Action action)
        {
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }
            
            Post(static state => ((Action)state)(), action);
        }
    }
}
