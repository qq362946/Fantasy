// ReSharper disable InconsistentNaming
namespace Fantasy;

/// <summary>
/// 为每个 Scene 管理独立线程和同步上下文。
/// </summary>
internal static class Scene_ThreadScheduler
{
    private static readonly Dictionary<UInt128, SceneThread> Threads = new();
    
    private sealed record SceneThread(Scene Scene, Thread Thread, SynchronizationContext Context)
    {
        public void Stop() => Context.Close();

        public void Join()
        {
            // Scene 可以在自己的回调中关闭，不能等待自身线程退出。
            if (Thread != Thread.CurrentThread)
            {
                Thread.Join();
            }
        }
    }

    public static void Add(Scene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);

        lock (Threads)
        {
            ObjectDisposedException.ThrowIf(scene.IsDisposed, scene);
            
            if (Threads.ContainsKey(scene.PeerId))
            {
                throw new InvalidOperationException($"Scene Address already exists: {scene.PeerId}.");
            }

            var context = new SynchronizationContext();
            var thread = new Thread(() => context.Run(scene))
            {
                IsBackground = true,
                Name = $"Fantasy.Scene.{scene.PeerId}"
            };

            Threads.Add(scene.PeerId, new SceneThread(scene, thread, context));
            scene.Context = context;

            try
            {
                // 登记和启动必须一起完成，避免关闭方拿到尚未启动的线程。
                thread.Start();
            }
            catch
            {
                Threads.Remove(scene.PeerId);
                scene.Context = null;
                context.Close();
                throw;
            }
        }
    }

    /// <summary>
    /// 投递到每个正在运行的 Scene 的线程上执行。
    /// </summary>
    public static void Post(Action<Scene> action)
    {
        lock (Threads)
        {
            foreach (var worker in Threads.Values)
            {
                var scene = worker.Scene;
                worker.Context.Post(() => action(scene));
            }
        }
    }

    public static void Remove(Scene scene)
    {
        SceneThread worker;
        
        lock (Threads)
        {
            if (!Threads.TryGetValue(scene.PeerId, out worker) || !ReferenceEquals(worker.Scene, scene))
            {
                return;
            }

            Threads.Remove(scene.PeerId);
            worker.Stop();
        }

        // 回调可能调用调度器，等待线程退出时不能持有登记表的锁。
        worker.Join();
    }

    public static void Close()
    {
        SceneThread[] workers;
        
        lock (Threads)
        {
            workers = Threads.Values.ToArray();
            Threads.Clear();
            
            foreach (var worker in workers)
            {
                worker.Stop();
            }
        }

        foreach (var worker in workers)
        {
            worker.Join();
        }
    }
}
