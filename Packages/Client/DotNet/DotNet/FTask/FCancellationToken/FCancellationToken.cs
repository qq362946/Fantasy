using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace Fantasy.Tasks
{
    /// <summary>
    /// 用于FTask取消的CancellationToken
    /// </summary>
    public sealed class FCancellationToken : IDisposable
    {
        private bool _isDispose;
        private bool _isCancel;
        // Cancel() 正在逐个执行回调。回调里调用 Dispose() 时不能马上放回缓存：会被立刻取走重用，而 Cancel() 还没执行完，
        // 接着遍历和清空的就是新使用者登记的回调了。
        private bool _isCancelling;
        private readonly HashSet<Action> _actions = new HashSet<Action>();
        /// <summary>
        /// 当前CancellationToken是否已经取消过了
        /// </summary>
        public bool IsCancel => _isDispose || _isCancel;
        /// <summary>
        /// 添加一个取消要执行的Action
        /// </summary>
        /// <param name="action"></param>
        public void Add(Action action)
        {
            if (_isDispose)
            {
                return;
            }

            if (_isCancel)
            {
                return;
            }
            
            _actions.Add(action);
        }
        /// <summary>
        /// 移除一个取消要执行的Action
        /// </summary>
        /// <param name="action"></param>
        public void Remove(Action action)
        {
            if (_isDispose)
            {
                return;
            }
            
            if (_isCancel)
            {
                return;
            }
            
            _actions.Remove(action);
        }
        /// <summary>
        /// 取消CancellationToken
        /// </summary>
        public void Cancel()
        {
            if (IsCancel)
            {
                return;
            }
            
            _isCancel = true;
            _isCancelling = true;
            
            foreach (var action in _actions)
            {
                try
                {
                    action.Invoke();
                }
                catch (Exception e)
                {
                    Log.Error(e);
                }
            }
            
            _actions.Clear();
            _isCancelling = false;

            // 回调里已经调过 Dispose()，留到现在才放回缓存。
            if (_isDispose)
            {
                Recycle();
            }
        }
        /// <summary>
        /// 销毁掉CancellationToken，会执行Cancel方法。
        /// </summary>
        public void Dispose()
        {
            if (_isDispose)
            {
                return;
            }

            if (!IsCancel)
            {
                Cancel();
                _isCancel = true;
            }
            
            _isDispose = true;

            // 由 Cancel() 执行完以后放回。
            if (_isCancelling)
            {
                return;
            }

            Recycle();
        }

        private void Recycle()
        {
            if (Caches.Count > 2000)
            {
                return;
            }

            Caches.Enqueue(this);
        }
        
        #region Static

        private static readonly ConcurrentQueue<FCancellationToken> Caches = new ConcurrentQueue<FCancellationToken>();

        /// <summary>
        /// 获取一个新的CancellationToken
        /// </summary>
        public static FCancellationToken ToKen
        {
            get
            {
                if (!Caches.TryDequeue(out var fCancellationToken))
                {
                    fCancellationToken = new FCancellationToken();
                }

                fCancellationToken._isCancel = false;
                fCancellationToken._isDispose = false;
                return fCancellationToken;
            }
        }

        #endregion
    }
}