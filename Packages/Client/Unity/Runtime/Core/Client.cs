using System;
using System.Threading.Tasks;

// ReSharper disable UnusedMember.Global
// ReSharper disable InconsistentNaming

namespace Fantasy
{
    public static class Client
    {
        private static FantasyRuntime _runtime;
        private static System.Threading.SynchronizationContext _previousContext;
        private static int _mainThreadId;
    
        public static bool IsClosing { get; private set; }
        public static int MaxMessageSize { get; private set; }
        
        public static SynchronizationContext Context { get; private set; }
        public static TimerScheduler TimerScheduler { get; private set; }

        /// <summary>
        /// 在菜单 Fantasy → 程序集注册 里注册的程序集全部初始化完成的 Task。Client.Start 时开始，Session.Connect 会先等它。
        /// </summary>
        public static Task Initialized { get; private set; } = Task.CompletedTask;
        
        public static void Start(ILog log = null, int maxMessageSize = ushort.MaxValue * 16)
        {
            if (Context != null)
            {
                throw new InvalidOperationException("Client is already running or closing.");
            }
            
            _mainThreadId = Environment.CurrentManagedThreadId;
            // 创建上下文（构造时会替换当前线程的上下文，关闭时还原）
            _previousContext = System.Threading.SynchronizationContext.Current;
            Context = new SynchronizationContext();
            TimerScheduler = new TimerScheduler();
            // 设置消息大小
            MaxMessageSize = maxMessageSize > 0 ? maxMessageSize : ushort.MaxValue * 16;
            // 初始化Log系统
            Log.Initialize(log);
            // 创建FantasyRuntime
            _runtime = FantasyRuntime.Initialize(Context, TimerScheduler);
            // 注册在 FantasySettings 里勾选的程序集（执行源生成器生成的 XXX_AssemblyInitializer）
            Initialized = FantasySettings.InitializeAssemblies();
        }
        
        /// <summary>
        /// Fantasy 只能在主线程使用（和 Unity API 一样）：Session、RPC 回调表、Socket 发送都没有加锁。
        /// 只在编辑器和 Development Build 里检查，正式包没有开销。
        /// </summary>
        [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        internal static void CheckMainThread()
        {
            if (_mainThreadId != 0 && Environment.CurrentManagedThreadId != _mainThreadId)
            {
                throw new InvalidOperationException("Fantasy APIs must be called on the Unity main thread.");
            }
        }

        public static void Close()
        {
            // CloseAll 会同步执行 Disconnected 回调，回调里再调用 Close 时直接返回。
            if (Context == null || _closing)
            {
                return;
            }

            _closing = true;

            try
            {
                Session.CloseAll();
            }
            finally
            {
                // 放在 finally 里：不管上面发生什么都要收尾，否则下次 Start 会报"已经在运行"，[Fantasy] 物体也留在场景里。
                var runtime = _runtime;
                _runtime = null;

                if (System.Threading.SynchronizationContext.Current == Context)
                {
                    System.Threading.SynchronizationContext.SetSynchronizationContext(_previousContext);
                }

                // 把还没执行的回调、以及之后才到期的 await 交还给原来的上下文。
                Context.Close(_previousContext);
                Context = null;
                _previousContext = null;
                TimerScheduler = null;
                _closing = false;

                // OnDestroy 也会调用 Close，上面已经把 Context 置空，不会重入。
                if (runtime != null)
                {
                    UnityEngine.Object.Destroy(runtime.gameObject);
                }
            }
        }

        private static bool _closing;
    }
}
