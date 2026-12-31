namespace Fantasy.Tasks
{
    /// <summary>
    /// 一次 WaitAll / WaitAny 的状态（池化对象）：还剩多少个任务没完成、第一个异常、以及交给调用方的那个任务。
    /// </summary>
    internal sealed class FTaskWaitAllSource : IObjectPool
    {
        // true 表示 WaitAny：第一个成功的任务就让调用方继续，其余任务照常等完并取走结果
        private bool _any;
        private int _remaining;
        private Exception _exception;
        // 交给调用方的任务；WaitAny 提前完成后置为 null，表示后面的结果都不用再通知
        private FTask _task;

        public bool IsRented { get; set; }

        public static FTask Start(IList<FTask> tasks, bool any)
        {
            var count = tasks.Count;
            var result = FTask.Create();

            if (count <= 0)
            {
                result.SetResult();
                return result;
            }

            var source = ObjectPool<FTaskWaitAllSource>.Rent();
            source._any = any;
            source._task = result;
            source._remaining = count;

            // 按下标访问：通过 IList 接口 foreach 会装箱一个枚举器。
            // 调用方要等本方法返回才能拿到 result 并挂上续体，所以循环期间不会有续体执行，列表不会被改动。
            for (var i = 0; i < count; i++)
            {
                var task = tasks[i];

                if (task.IsCompleted)
                {
                    // 已经完成的任务直接取结果，不需要注册回调。
                    source.Complete(task);
                }
                else
                {
                    ObjectPool<FTaskWaitAllItem>.Rent().Start(source, task);
                }
            }

            return result;
        }

        /// <summary>
        /// 取走一个已完成任务的结果（同时把它归还到池），并在满足条件时让调用方继续
        /// </summary>
        public void Complete(FTask task)
        {
            Exception error = null;

            try
            {
                task.GetResult();
            }
            catch (Exception e)
            {
                error = e;
            }

            FTask result = null;
            Exception exception = null;

            // 各个任务可能在不同的线程上完成（每个 Session 有自己的线程，没有同步上下文的调用方在线程池上继续），
            // 计数和下面几个字段必须在锁里读写，否则会少减，调用方永远等不到结果。
            lock (this)
            {
                // 只保留第一个异常：WaitAll 要等所有任务结束后才抛出，WaitAny 只有全部失败时才抛出。
                if (error != null)
                {
                    _exception ??= error;
                }

                if (_any && error == null && _task != null)
                {
                    // WaitAny：第一个成功的任务，调用方可以继续了。
                    result = _task;
                    _task = null;
                }

                if (--_remaining <= 0)
                {
                    if (_task != null)
                    {
                        result = _task;
                        exception = _exception;
                        _task = null;
                    }

                    _exception = null;
                    ObjectPool<FTaskWaitAllSource>.Return(this);
                }
            }

            if (result == null)
            {
                return;
            }

            // 完成调用方的任务必须是最后一步，而且要在锁外，之后不能再碰 this：
            // SetResult 会同步执行续体，续体里可能完成本次等待剩下的任务（重入本方法并把本对象归还），
            // 也可能立刻再调用 WaitAll / WaitAny 并租到本对象。
            if (exception != null)
            {
                result.SetException(exception);
            }
            else
            {
                result.SetResult();
            }
        }
    }

    /// <summary>
    /// WaitAll / WaitAny 里一个尚未完成的任务的回调（池化对象）。委托在构造时创建一次，对象池复用时不再分配。
    /// </summary>
    internal sealed class FTaskWaitAllItem : IObjectPool
    {
        private readonly Action _onCompleted;
        private FTask _task;
        private FTaskWaitAllSource _source;

        public bool IsRented { get; set; }

        public FTaskWaitAllItem()
        {
            _onCompleted = OnCompleted;
        }

        public void Start(FTaskWaitAllSource source, FTask task)
        {
            _source = source;
            _task = task;
            task.UnsafeOnCompleted(_onCompleted);
        }

        private void OnCompleted()
        {
            var source = _source;
            var task = _task;
            _source = null;
            _task = null;
            ObjectPool<FTaskWaitAllItem>.Return(this);
            source.Complete(task);
        }
    }
}
