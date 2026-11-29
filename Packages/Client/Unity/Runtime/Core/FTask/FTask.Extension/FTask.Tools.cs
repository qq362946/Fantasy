using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
// ReSharper disable ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
// ReSharper disable ClassCannotBeInstantiated

#pragma warning disable CS8625 // Cannot convert null literal to non-nullable reference type.
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
namespace Fantasy.Tasks
{
    public partial class FTask
    {
        /// <summary>
        /// 创建并运行一个异步任务
        /// </summary>
        /// <param name="factory"></param>
        /// <returns></returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static FTask Run(Func<FTask> factory)
        {
            return factory();
        }

        /// <summary>
        /// 创建并运行一个带有结果的异步任务
        /// </summary>
        /// <param name="factory"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static FTask<T> Run<T>(Func<FTask<T>> factory)
        {
            return factory();
        }

        /// <summary>
        /// 等待所有任务完成
        /// </summary>
        /// <param name="tasks"></param>
        public static FTask WaitAll(IList<FTask> tasks)
        {
            // 不使用 async 和局部函数：原来的写法每次调用都要分配一个闭包和一个装箱的枚举器。
            return FTaskWaitAllSource.Start(tasks, false);
        }

        /// <summary>
        /// 等待其中一个任务完成
        /// </summary>
        /// <param name="tasks"></param>
        public static FTask WaitAny(List<FTask> tasks)
        {
            // 第一个成功的任务就完成；全部失败时抛出第一个异常。其余任务仍会被等完并取走结果。
            return FTaskWaitAllSource.Start(tasks, true);
        }
    }
}