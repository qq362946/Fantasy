#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
#pragma warning disable CS8625 // Cannot convert null literal to non-nullable reference type.

namespace Fantasy.Tasks
{
    /// <summary>
    /// 一个异步任务
    /// </summary>
    public partial class FTask : IObjectPool
    {
        public bool IsRented { get; set; }
        
        /// <summary>
        /// 创建一个空的任务
        /// </summary>
        public static FTaskCompleted CompletedTask => new FTaskCompleted();

        /// <summary>
        /// 创建一个任务
        /// </summary>
        /// <param name="isPool">是否从对象池中创建</param>
        /// <returns></returns>
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static FTask Create(bool isPool = true)
        {
            return !isPool ? new FTask() : ObjectPool<FTask>.Rent();
        }

        private void Return()
        {
            if (!IsRented)
            {
                return;
            }

            _exception = null;
            _continuation.Reset();
            _status = STaskStatus.Pending;
            ObjectPool<FTask>.Return(this);
        }
    }

    /// <summary>
    /// 一个异步任务
    /// </summary>
    /// <typeparam name="T">任务的泛型类型</typeparam>
    public partial class FTask<T> : IObjectPool
    {
        public bool IsRented { get; set; }
        
        /// <summary>
        /// 创建一个任务
        /// </summary>
        /// <param name="isPool">是否从对象池中创建</param>
        /// <returns></returns>
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static FTask<T> Create(bool isPool = true)
        {
            if (!isPool)
            {
                return new FTask<T>();
            }
            
            return ObjectPool<FTask<T>>.Rent();
        }

        /// <summary>
        /// 创建一个已完成的任务，并设置结果值
        /// </summary>
        /// <param name="result">任务结果</param>
        /// <returns>已完成的 FTask</returns>
        [DebuggerHidden]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static FTask<T> FromResult(T result)
        {
            var fTask = Create();
            fTask.SetResult(result);
            return fTask;
        }

        private void Return()
        {
            if (!IsRented)
            {
                return;
            }

            _value = default!;
            _exception = null;
            _continuation.Reset();
            _status = STaskStatus.Pending;
            
            ObjectPool<FTask<T>>.Return(this);
        }
    }
}