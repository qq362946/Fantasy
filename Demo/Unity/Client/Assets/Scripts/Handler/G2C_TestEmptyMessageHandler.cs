using System;
using System.Threading.Tasks;
using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Handler
{
    /// <summary>
    /// 接收 Gate 主动推来的 G2C_TestEmptyMessage。例子在等推送前放一个 Waiter 进来，收到时完成它。
    /// Unity 下消息处理器在主线程上执行，这里顺便记下执行它的线程和帧，测试用来核对。
    /// </summary>
    [Message]
    public sealed class G2C_TestEmptyMessageHandler : Message<G2C_TestEmptyMessage>
    {
        public static TaskCompletionSource<bool> Waiter;
        public static int LastThreadId;
        public static int LastFrame;

        protected override async FTask Run(Session session, G2C_TestEmptyMessage message)
        {
            LastThreadId = Environment.CurrentManagedThreadId;
            // Time 只能在主线程上访问，能取到就说明确实在主线程。
            LastFrame = UnityEngine.Time.frameCount;
            Waiter?.TrySetResult(true);
            await FTask.CompletedTask;
        }
    }
}
