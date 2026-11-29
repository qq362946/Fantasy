namespace Fantasy;

internal enum WaitCoroutineLockState : byte
{
    /// <summary>
    /// 已释放，或者尚未初始化。
    /// </summary>
    Released = 0,
    
    /// <summary>
    /// 正在排队，等待获锁。
    /// </summary>
    Waiting = 1,
    
    /// <summary>
    /// 已选中作为下一位，获锁通知尚未执行。
    /// </summary>
    GrantPending = 2,
    
    /// <summary>
    /// 已获锁，调用者正在使用。
    /// </summary>
    Holding = 3
}