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
    /// 消息头长度（消息体长度在消息头占用的长度 + 协议编号在消息头占用的长度 + RPCId长度 + PeerId长度）
    /// </summary>
    public const int PacketHeadLength = PacketLength + ProtocolCodeLength + RpcIdLength + PeerIdLength;
}