namespace Fantasy
{
    /// <summary>
    /// Session 断开的原因。
    /// </summary>
    public enum SessionDisconnectReason
    {
        /// <summary>
        /// 本地主动断开：调用了 Session.Dispose、Session.CloseAll 或关闭了 Client。
        /// </summary>
        Local = 0,
        /// <summary>
        /// 远端正常关闭了连接。
        /// </summary>
        RemoteClosed = 1,
        /// <summary>
        /// 网络错误：连接被重置、发送或接收失败等。
        /// </summary>
        NetworkError = 2,
        /// <summary>
        /// 收到无法解析或处理的数据包，本地强制断开。
        /// </summary>
        ProtocolError = 3,
        /// <summary>
        /// 心跳超时：超过设定时间没有收到服务器的任何数据。
        /// </summary>
        HeartbeatTimeout = 4
    }
}
