using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
// ReSharper disable ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
// ReSharper disable ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
// ReSharper disable CheckNamespace
// ReSharper disable ClassCannotBeInstantiated
#pragma warning disable CS1591 // Missing XML comment for publicly visible type or member
#pragma warning disable CS8602 // Dereference of a possibly null reference.
#pragma warning disable CS8603 // Possible null reference return.
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
#pragma warning disable CS8625 // Cannot convert null literal to non-nullable reference type.

namespace Fantasy.Tasks
{
    // 完成与注册 continuation 可能分别发生在连接上下文和调用方上下文。
    // 已完成标记与 continuation 共用一个原子槽，先发生的一方不会漏掉另一方。
    internal struct FTaskContinuation
    {
        private static readonly Action Completed = static () => { };
        private Action _callback;
        private int _completing;

        internal bool IsCompleted => ReferenceEquals(Volatile.Read(ref _callback), Completed);

        internal void Register(Action action)
        {
            ArgumentNullException.ThrowIfNull(action);
            var previous = Interlocked.CompareExchange(ref _callback, action, null);
            if (ReferenceEquals(previous, Completed))
            {
                action();
            }
            else if (previous != null)
            {
                throw new InvalidOperationException("FTask only supports one pending continuation.");
            }
        }

        internal void BeginCompletion()
        {
            if (Interlocked.Exchange(ref _completing, 1) != 0)
            {
                throw new InvalidOperationException("The task has been completed");
            }
        }

        internal void PublishResult() => Interlocked.Exchange(ref _callback, Completed)?.Invoke();

        internal void Reset()
        {
            _callback = null;
            _completing = 0;
        }
    }

    public enum STaskStatus : byte
    {
        Pending = 0, // The operation has not yet completed.
        Succeeded = 1, // The operation completed successfully.
        Faulted = 2 // The operation completed with an error.
    }
    
    [AsyncMethodBuilder(typeof(AsyncFTaskMethodBuilder))]
    public sealed partial class FTask : ICriticalNotifyCompletion, IObjectPool
    {
        private FTaskContinuation _continuation;
        private ExceptionDispatchInfo _exception;
        private STaskStatus _status = STaskStatus.Pending;
        public bool IsCompleted
        {
            [DebuggerHidden]
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _continuation.IsCompleted;
        }

        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FTask GetAwaiter() => this;
        
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private async FVoid InnerCoroutine()
        {
            await this;
        }
        
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Coroutine()
        {
            InnerCoroutine().Coroutine();
        }
        
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void GetResult()
        {
            if (!IsCompleted)
                throw new NotSupportedException("Direct call to getResult is not allowed");

            switch (_status)
            {
                case STaskStatus.Succeeded:
                {
                    Return();
                    return;
                }
                case STaskStatus.Faulted:
                {
                    var exception = _exception;
                    Return();
                    exception.Throw();
                    return;
                }
                default:
                {
                    throw new NotSupportedException("Direct call to getResult is not allowed");
                }
            }
        }
        
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetResult()
        {
            _continuation.BeginCompletion();
            _status = STaskStatus.Succeeded;

            _continuation.PublishResult();
        }
        
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void OnCompleted(Action action)
        {
            UnsafeOnCompleted(action);
        }
        
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void UnsafeOnCompleted(Action action) => _continuation.Register(action);
       
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetException(System.Exception exception)
        {
            _continuation.BeginCompletion();
            _status = STaskStatus.Faulted;
            _exception = ExceptionDispatchInfo.Capture(exception);
            
            _continuation.PublishResult();
        }
    }

    [AsyncMethodBuilder(typeof(AsyncFTaskMethodBuilder<>))]
    public sealed partial class FTask<T> : ICriticalNotifyCompletion
    {
        private T _value;
        private FTaskContinuation _continuation;
        private ExceptionDispatchInfo _exception;
        private STaskStatus _status = STaskStatus.Pending;
        public bool IsCompleted
        {
            [DebuggerHidden]
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _continuation.IsCompleted;
        }
        
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public FTask<T> GetAwaiter() => this;
        
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [DebuggerHidden]
        private async FVoid InnerCoroutine()
        {
            await this;
        }
        
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Coroutine()
        {
            InnerCoroutine().Coroutine();
        }
        
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public T GetResult()
        {
            if (!IsCompleted)
                throw new NotSupportedException("Direct call to getResult is not allowed");

            switch (_status)
            {
                case STaskStatus.Succeeded:
                {
                    var value = _value;
                    Return();
                    return value;
                }
                case STaskStatus.Faulted:
                {
                    var exception = _exception;
                    Return();
                    exception.Throw();
                    return default;
                }
                default:
                {
                    throw new NotSupportedException("Direct call to getResult is not allowed");
                }
            }
        }
        
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetResult(T value)
        {
            _continuation.BeginCompletion();
            _value = value;
            _status = STaskStatus.Succeeded;

            _continuation.PublishResult();
        }
        
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void OnCompleted(Action action)
        {
            UnsafeOnCompleted(action);
        }
        
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void UnsafeOnCompleted(Action action) => _continuation.Register(action);
        
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetException(System.Exception exception)
        {
            _continuation.BeginCompletion();
            _status = STaskStatus.Faulted;
            _exception = ExceptionDispatchInfo.Capture(exception);
            
            _continuation.PublishResult();
        }
    }
}