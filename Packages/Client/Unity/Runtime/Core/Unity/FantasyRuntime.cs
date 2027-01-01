using System.Runtime.CompilerServices;
using UnityEngine;
using ThreadContext = System.Threading.SynchronizationContext;

[assembly: InternalsVisibleTo("Fantasy-Next.Unity.Editor")]

namespace Fantasy
{
    public sealed class FantasyRuntime : MonoBehaviour
    {
        public const string VERSION = "Fantasy.Next.Unity 1.0.7";

        private SynchronizationContext _context;
        private TimerScheduler _timerScheduler;
        
        internal static FantasyRuntime Initialize(SynchronizationContext context, TimerScheduler timerScheduler)
        {
            var fantasyRuntime = new GameObject("[Fantasy]").AddComponent<FantasyRuntime>();
            fantasyRuntime._context = context;
            fantasyRuntime._timerScheduler = timerScheduler;
            return fantasyRuntime;
        }

        private void Awake()
        {
            DontDestroyOnLoad(this);
        }

        private void OnApplicationQuit()
        {
            Client.Close();
        }

        private void OnDestroy()
        {
            // 场景里被手动销毁时也要断开连接，否则 Socket 留着却再也没有 Update 来驱动。
            // Close 后同一帧里又 Start 的话，旧组件的 OnDestroy 晚到，不能关掉新的客户端。
            if (Client.Context == _context)
            {
                Client.Close();
            }
        }

        private void Update()
        {
            // 让本轮启动的异步操作（如 WebSocket 收包）继续回到 Fantasy 队列。
            // 离开 Update 时恢复原上下文，否则 Unity 无法处理已投递到自己队列的任务。
            var previous = ThreadContext.Current;
            ThreadContext.SetSynchronizationContext(_context);
            try
            {
                _timerScheduler.Update();
                _context.Update();
            }
            finally
            {
                ThreadContext.SetSynchronizationContext(previous);
            }
        }
    }
}