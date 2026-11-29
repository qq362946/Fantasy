// ReSharper disable CheckNamespace

using System.Runtime.CompilerServices;

namespace Fantasy.Network.Message;

/// <summary>
/// 提供关于消息包的常量定义。
/// </summary>
internal struct Packet
{
    /// <summary>
    /// 消息体长度在消息头占用的长度
    /// </summary>
    public const int PacketLength = sizeof(int);
    
    /// <summary>
    /// 协议编号在消息头占用的长度
    /// </summary>
    public const int ProtocolCodeLength = sizeof(uint);
    
    /// <summary>
    /// PeerId长度
    /// </summary>
    public const int PeerIdLength = 16;
    
    /// <summary>
    /// RpcId在消息头占用的长度
    /// </summary>
    public const int RpcIdLength = sizeof(uint);
    
    /// <summary>
    /// RPCId所在的位置
    /// </summary>
    public const int RpcIdLocation = PacketLength + ProtocolCodeLength;
    
    /// <summary>
    /// PeerId所在的位置
    /// </summary>
    public const int PeerIdLocation = PacketLength + ProtocolCodeLength + RpcIdLength;
    
    /// <summary>
    /// 外网消息头长度（消息体长度在消息头占用的长度 + 协议编号在消息头占用的长度 + RPCId长度）。
    /// 客户端和服务器之间的包头不带 PeerId。
    /// </summary>
    public const int OuterPacketHeadLength = PacketLength + ProtocolCodeLength + RpcIdLength;

    /// <summary>
    /// 内网消息头长度（外网消息头 + PeerId长度）。前面的字段和外网消息头的位置完全一致。
    /// </summary>
    public const int InnerPacketHeadLength = OuterPacketHeadLength + PeerIdLength;
}