using System.Collections.Concurrent;

namespace Fantasy;

internal static class PooledPostExtensions
{
    internal static bool PostPooled<TState>(this System.Threading.SynchronizationContext context, Action<TState> callback, TState state)
    {
        ArgumentNullException.ThrowIfNull(callback);

        if (!WorkItem<TState>.Pool.TryTake(out var item))
        {
            item = new WorkItem<TState>();
        }

        item.Callback = callback;
        item.State = state;
        
        static void Run(object value) => ((WorkItem<TState>)value).Run();
        
        if (context is Fantasy.SynchronizationContext owner)
        {
            if (owner.TryPost(Run, item))
            {
                return true;
            }

            item.Return();
            return false;
        }
        
        context.Post(Run, item);
        return true;
    }
    
    private sealed class WorkItem<TState>
    {
        internal static readonly ConcurrentBag<WorkItem<TState>> Pool = new();
        internal Action<TState> Callback;
        internal TState State;
    
        internal void Run()
        {
            try
            {
                Callback(State);
            }
            finally
            {
                Return();
            }
        }
        
        internal void Return()
        {
            Callback = null;
            State = default;
            Pool.Add(this);
        }
    }
}