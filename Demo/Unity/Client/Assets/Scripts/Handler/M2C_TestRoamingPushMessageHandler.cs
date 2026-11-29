using System.Collections.Generic;
using System.Threading.Tasks;
using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Handler
{
    /// <summary>
    /// 接收 Map 经 Terminus.SendToClient 推来的消息。收到的 Tag 放进队列，例子按顺序取出来核对。
    /// </summary>
    [Message]
    public sealed class M2C_TestRoamingPushMessageHandler : Message<M2C_TestRoamingPushMessage>
    {
        public static readonly PushQueue Received = new PushQueue();

        protected override async FTask Run(Session session, M2C_TestRoamingPushMessage message)
        {
            Received.Add(message.Tag);
            await FTask.CompletedTask;
        }
    }

    /// <summary>
    /// 推送队列。DotNet 版用 Channel，Unity 没有 System.Threading.Channels；
    /// Fantasy 在 Unity 里只在主线程上运行，所以一个普通队列加一个等待者就够了，不需要加锁。
    /// </summary>
    public sealed class PushQueue
    {
        private readonly Queue<string> _items = new Queue<string>();
        private TaskCompletionSource<string> _waiter;

        public void Add(string item)
        {
            if (_waiter == null)
            {
                _items.Enqueue(item);
                return;
            }

            var waiter = _waiter;
            _waiter = null;
            waiter.TrySetResult(item);
        }

        public void Clear()
        {
            _items.Clear();
        }

        /// <summary>
        /// 取下一条推送；队列空时等到下一条到达。
        /// </summary>
        public Task<string> Next()
        {
            if (_items.Count > 0)
            {
                return Task.FromResult(_items.Dequeue());
            }

            _waiter = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            return _waiter.Task;
        }
    }
}
