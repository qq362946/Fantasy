using System.Collections.Concurrent;

namespace Fantasy;

/// <summary>
/// 管理客户端所有 Session 的专属线程
/// </summary>
internal static class ThreadScheduler
{
    private static readonly Dictionary<long, SessionThread> Threads = new();
    
    private sealed record SessionThread(Session Session, Thread Thread, SynchronizationContext Context)
    {
        public void Stop() => Context.Close();

        public void Join()
        {
            // Session 可以在自己的回调中关闭，不能等待自身线程退出。
            if (Thread != Thread.CurrentThread)
            {
                Thread.Join();
            }
        }
    }

    public static void Add(Session session)
    {
        ArgumentNullException.ThrowIfNull(session);

        lock (Threads)
        {
            ObjectDisposedException.ThrowIf(session.IsDisposed, session);
            
            if (Threads.ContainsKey(session.Id))
            {
                throw new InvalidOperationException($"Scene Id already exists: {session.Id}.");
            }

            var context = new SynchronizationContext { OnDrained = session.FailPendingCalls, OnTick = session.TimerScheduler.Update };
            var thread = new Thread(context.Run)
            {
                IsBackground = true,
                Name = $"Fantasy.Session.{session.Id}"
            };
            
            Threads.Add(session.Id, new SessionThread(session, thread, context));
            session.Context = context;
            
            try
            {
                // 登记和启动必须一起完成，避免关闭方拿到尚未启动的线程。
                thread.Start();
            }
            catch
            {
                Threads.Remove(session.Id);
                session.Context = null;
                context.Close();
                throw;
            }
        }
    }
    
    public static void Remove(Session session)
    {
        SessionThread worker;
        
        lock (Threads)
        {
            if (!Threads.TryGetValue(session.Id, out worker) || !ReferenceEquals(worker.Session, session))
            {
                return;
            }

            Threads.Remove(session.Id);
            worker.Stop();
        }
        
        worker.Join();
    }
    
    public static void Close()
    {
        SessionThread[] workers;
        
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
