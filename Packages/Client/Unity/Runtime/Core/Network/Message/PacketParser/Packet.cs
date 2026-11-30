// ReSharper disable CheckNamespace
namespace Fantasy.Network.Message
{
    /// <summary>
    /// 提供关于消息包的常量定义。
    /// </summary>
    internal struct Packet
    {
        /// <summary>
        /// 客户端和服务器之间的协议版本，连接后握手时和服务器核对，必须和服务器 Packet.ProtocolVersion 的值一致。
        /// 包头布局或框架层协议（握手、心跳等）有不兼容的改动时加 1；业务协议的变化不算。
        /// </summary>
        public const uint ProtocolVersion = 1;

        /// <summary>
        /// 消息体长度在消息头占用的长度
        /// </summary>
        public const int PacketLength = sizeof(int);
    
        /// <summary>
        /// 协议编号在消息头占用的长度
        /// </summary>
        public const int ProtocolCodeLength = sizeof(uint);
    
        /// <summary>
        /// RpcId在消息头占用的长度
        /// </summary>
        public const int RpcIdLength = sizeof(uint);
    
        /// <summary>
        /// RPCId所在的位置
        /// </summary>
        public const int RpcIdLocation = PacketLength + ProtocolCodeLength;
    
        /// <summary>
        /// 消息头长度（消息体长度在消息头占用的长度 + 协议编号在消息头占用的长度 + RPCId长度）。
        /// 客户端和服务器之间的包头不带 PeerId，PeerId 只在服务器之间使用。
        /// </summary>
        public const int PacketHeadLength = PacketLength + ProtocolCodeLength + RpcIdLength;
    }
}