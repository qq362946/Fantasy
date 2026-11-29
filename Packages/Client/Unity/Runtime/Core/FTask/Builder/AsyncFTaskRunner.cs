using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Fantasy.Tasks
{

    internal interface IAsyncFTaskRunner
    {
        Action MoveNext { get; }
        void Complete();
    }

    internal sealed class AsyncFTaskRunner<TStateMachine> : IAsyncFTaskRunner, IObjectPool
        where TStateMachine : IAsyncStateMachine
    {
        private TStateMachine _stateMachine;
        // 完成回调和重入的 MoveNext 全部返回后才能复用状态机。
        private int _references = 1;

        public bool IsRented { get; set; }
        public Action MoveNext { get; }

        public AsyncFTaskRunner() => MoveNext = Run;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Action GetContinuation(ref TStateMachine stateMachine, ref IAsyncFTaskRunner runner)
        {
            if (runner == null)
            {
                var instance = ObjectPool<AsyncFTaskRunner<TStateMachine>>.Rent();
                // 先更新 Builder 再复制，确保副本引用同一个 runner。
                runner = instance;
                instance._stateMachine = stateMachine;
            }

            return runner.MoveNext;
        }

        private void Run()
        {
            Interlocked.Increment(ref _references);
            try { _stateMachine.MoveNext(); }
            finally { Release(); }
        }

        public void Complete() => Release();

        private void Release()
        {
            if (Interlocked.Decrement(ref _references) != 0) return;
            _stateMachine = default;
            _references = 1;
            ObjectPool<AsyncFTaskRunner<TStateMachine>>.Return(this);
        }
    }
}
