using System;
// ReSharper disable CheckNamespace
// ReSharper disable InconsistentNaming

namespace Fantasy.Network.KCP
{
    /// <summary>
    /// 每个 UDP 包第 1 个字节的类型，后面 4 个字节是 ChannelId。
    /// </summary>
    internal enum KcpHeader : byte
    {
        None = 0x00,
        RequestConnection = 0x01,
        WaitConfirmConnection = 0x02,
        ConfirmConnection = 0x03,
        RepeatChannelId = 0x04,
        ReceiveData = 0x06,
        Disconnect = 0x07
    }
}
