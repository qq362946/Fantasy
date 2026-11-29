using Fantasy.Helper;
// ReSharper disable UnusedMember.Global
// ReSharper disable InconsistentNaming

namespace Fantasy;

public static class Client
{
    public const string VERSION = "Fantasy.DotNet 1.0.0";
    
    private static Task _closeTask;
    private static Thread _thread;
   
    private static readonly Lock LifecycleLock = new();
    
    public static bool IsClosing { get; private set; }
    public static int MaxMessageSize { get; private set; }
    public static SynchronizationContext Context { get; private set; }

    /// <summary>
    /// 启动客户端后台线程，由宿主管理客户端的生命周期。
    /// </summary>
    public static void Run(ILog log = null, int maxMessageSize = ushort.MaxValue * 16) => Start(log, maxMessageSize);

    /// <summary>
    /// 在当前线程运行控制台异步入口，自动安装并驱动同步上下文。
    /// 入口完成或抛出异常后等待客户端关闭，再恢复原同步上下文并返回。
    /// </summary>
    public static void Run(Func<Task> action, ILog log = null, int maxMessageSize = ushort.MaxValue * 16)
    {
        ArgumentNullException.ThrowIfNull(action);

        SynchronizationContext.Run(async () =>
        {
            Start(log, maxMessageSize);
            try
            {
                await action();
            }
            finally
            {
                await CloseAsync();
            }
        });
    }

    /// <summary>
    /// 启动客户端后台线程；WPF、WinForms 等已有同步上下文的应用可直接调用。
    /// 控制台需要保持 await 前后线程一致时使用 Run。
    /// </summary>
    /// <param name="log"></param>
    /// <param name="maxMessageSize">单条消息最大字节数，默认1048560（约1 MB）。</param>
    public static void Start(ILog log = null, int maxMessageSize = ushort.MaxValue * 16)
    {
        lock (LifecycleLock)
        {
            if (_thread != null || _closeTask is { IsCompleted: false })
            {
                throw new InvalidOperationException("Client is already running or closing.");
            }

            _closeTask = null;
            IsClosing = false;
            Context = new SynchronizationContext();
            MaxMessageSize = maxMessageSize > 0 ? maxMessageSize : ushort.MaxValue * 16;

            _thread = new Thread(Context.Run)
            {
                IsBackground = true
            };

            try
            {
                _thread.Start();
                Context.Post(() =>
                {
                    // 初始化Log系统
                    Log.Initialize(log);
                    // 精度处理（只针对Windows下有作用、其他系统没有这个问题、一般也不会用Windows来做服务器的）
                    WinPeriod.Initialize();
                });
            }
            catch
            {
                Context.Close();
                Context = null;
                _thread = null;
                throw;
            }
        }
    }

    /// <summary>
    /// 关闭客户端
    /// </summary>
    public static Task CloseAsync()
    {
        lock (LifecycleLock)
        {
            if (_closeTask == null || _closeTask.IsFaulted || _closeTask.IsCanceled)
            {
                IsClosing = true;
                _closeTask = Task.Run(CloseCoreAsync);
            }
            return _closeTask;
        }
    }

    private static async Task CloseCoreAsync()
    {
        try
        {
            await Session.CloseAll().ConfigureAwait(false);
        }
        catch
        {
            IsClosing = false;
            throw;
        }
        
        ThreadScheduler.Close();
        Context?.Close();
        
        var thread = _thread;
        _thread = null;
        if (thread != Thread.CurrentThread)
        {
            thread?.Join();
        }

        Context = null;
    }
}
