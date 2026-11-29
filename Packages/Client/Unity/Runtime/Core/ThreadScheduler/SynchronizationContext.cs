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
            
            _queue.Enqueue((callback, state));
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
