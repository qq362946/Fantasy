using System.Runtime.CompilerServices;
using Fantasy.Tasks;

namespace Fantasy;

public static class CoroutineLockHelper
{
    /// <summary>
    /// 创建独立的协程锁，不注册到 CoroutineLockScheduler。
    /// 所有持有者和等待者结束后，由调用方调用 Dispose 释放。
    /// </summary>
    /// <param name="scene">所属场景</param>
    /// <param name="lockDuty">锁职责</param>
    /// <returns>独立的协程锁实例</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CoroutineLock CreateCoroutineLock(this Scene scene, long lockDuty)
    {
        return CoroutineLock.Create(scene, lockDuty);
    }

    /// <summary>
    /// 等待上一个任务完成
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="lockDuty">锁职责</param>
    /// <param name="waitForId">需要等待的Id</param>
    /// <param name="tag">可选的诊断标记，包含在超时异常中</param>
    /// <param name="timeOut">等待获锁的超时毫秒数；默认30000毫秒。超时抛出 TimeoutException，不释放当前持有者的锁</param>
    /// <returns></returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FTask<WaitCoroutineLock> WaitCoroutineLock(this Scene scene, long lockDuty,long waitForId, string tag = null, int timeOut = 30000)
    {
        return scene.CoroutineLockScheduler.Wait(lockDuty, waitForId, tag, timeOut);
    }

    /// <summary>
    /// 按照先入先出的顺序，释放最早的一个协程锁
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="lockDuty">锁职责</param>
    /// <param name="waitForId">锁队列Id</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ReleaseCoroutineLock(this Scene scene, long lockDuty, long waitForId)
    {
        scene.CoroutineLockScheduler.Release(lockDuty, waitForId);
    }
}