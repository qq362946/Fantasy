using System;
using System.Collections;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;

namespace Fantasy.Tests
{
    internal static class TestHelpers
    {
        /// <summary>
        /// Unity Test Framework 1.1 不支持 async 测试，用 yield return Wait(task) 等一个 Task。
        /// 等待期间每帧都会执行 FantasyRuntime.Update，网络回调和 await 之后的代码照常运行。
        /// Task 失败时原样抛出它的异常，测试即失败。
        /// </summary>
        public static IEnumerator Wait(Task task, double timeoutSeconds = 15)
        {
            var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);

            while (!task.IsCompleted)
            {
                if (DateTime.UtcNow > deadline)
                {
                    throw new TimeoutException($"{timeoutSeconds} 秒内没有完成");
                }

                yield return null;
            }

            if (task.IsFaulted)
            {
                ExceptionDispatchInfo.Capture(task.Exception.GetBaseException()).Throw();
            }
        }

        /// <summary>
        /// 等一个应当失败的 Task，返回它的异常。
        /// </summary>
        public static IEnumerator WaitFailure(Task task, Action<Exception> onFailure, double timeoutSeconds = 15)
        {
            var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);

            while (!task.IsCompleted)
            {
                if (DateTime.UtcNow > deadline)
                {
                    throw new TimeoutException($"{timeoutSeconds} 秒内没有完成，应当很快失败");
                }

                yield return null;
            }

            if (!task.IsFaulted)
            {
                throw new Exception("Task 应当失败，却成功了");
            }

            onFailure(task.Exception.GetBaseException());
        }
    }
}
