using System;
using KCP;
// ReSharper disable CheckNamespace
// ReSharper disable InconsistentNaming

namespace Fantasy.Network.KCP
{
    internal sealed class KCPSettings
    {
        public int Mtu { get; private set; }
        public int SendWindowSize { get; private set; }
        public int ReceiveWindowSize { get; private set; }
        public int MaxSendWindowSize { get; private set; }

        public static KCPSettings Create()
        {
            var settings = new KCPSettings();

            // mtu 设置 470 的原因:
            // 1、mtu设置过大有可能路由器过滤掉
            // 2、降低 mtu 到 470，同样数据虽然会发更多的包，但是小包在路由层优先级更高
            settings.Mtu = 470;
            settings.SendWindowSize = 8192;
            settings.ReceiveWindowSize = ushort.MaxValue;
            // KCP等待发送的数据超过两倍发送窗口时断开连接。
            // 队列阈值至少容纳一条最大消息，避免下一次发送立即触发断连。
            settings.MaxSendWindowSize = Math.Max(settings.SendWindowSize * 2, settings.ReceiveWindowSize);

            return settings;
        }
    }

    internal static class KCPFactory
    {
        /// <summary>
        /// KCP 输出缓冲前预留的字节：1 字节 KcpHeader + 4 字节 ChannelId。
        /// </summary>
        public const int FANTASY_KCP_RESERVED_HEAD = 5;

        public static Kcp Create(KCPSettings kcpSettings, uint conv, KcpCallback output)
        {
            var kcp = new Kcp(conv, output, FANTASY_KCP_RESERVED_HEAD, kcpSettings.Mtu);
            kcp.SetNoDelay(1, 5, 2, 1);
            kcp.SetWindowSize(kcpSettings.SendWindowSize, kcpSettings.ReceiveWindowSize);
            kcp.SetMinrto(30);
            return kcp;
        }
    }
}
