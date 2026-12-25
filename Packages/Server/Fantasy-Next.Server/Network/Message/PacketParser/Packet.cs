// ReSharper disable CheckNamespace

using System.Buffers.Binary;
using Fantasy.Serialize;
using Fantasy.Stream;

namespace Fantasy.Network.Message;

/// <summary>
/// 提供关于消息包的常量定义。
/// </summary>
internal struct Packet
{
    /// <summary>
    /// 客户端和服务器之间的协议版本。包头布局或框架层协议（握手、心跳等）有不兼容的改动时加 1，
    /// 并且要和两个客户端 Packet.ProtocolVersion 的值保持一致；业务协议的变化不算。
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
    /// PeerId所在的位置（只有内网包头有）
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

    // 单发同步编码后归还消息，通道持有已编码的流。
    // 广播由 BroadcastPacket 管理初始引用，同一外网帧可以供多个通道只读发送。
    internal static NetworkPackStream Pack(Scene scene, NetworkTarget target, Type type, IMessage message, uint rpcId, UInt128 peerId)
    {
        try
        {
            return Encode(scene, target, type, message, rpcId, peerId);
        }
        finally
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }
        }
    }

    internal static NetworkPackStream Encode(Scene scene, NetworkTarget target, Type type, IMessage message, uint rpcId, UInt128 peerId)
    {
        var opCode = message.OpCode();
        var headLength = target == NetworkTarget.Inner ? InnerPacketHeadLength : OuterPacketHeadLength;
        var packet = NetworkBufferPool.Rent(NetworkStreamSource.Pack, headLength);
        try
        {
            // 传输通道决定包头。Outer 协议经内网转发时仍使用 Protobuf。
            if (target == NetworkTarget.Outer || opCode >> 31 == (uint)ProtocolScope.Outer)
            {
                scene.ProtoBufSerialize.Serialize(type, message, packet);
            }
            else
            {
                MemoryPackSerialize.Serialize(type, message, packet);
            }

            var length = (int)packet.Position - headLength;
            if (length < -1 || length > Config.Network.MaxMessageSize)
            {
                throw new Exception($"Message content exceeds {Config.Network.MaxMessageSize} bytes");
            }
            WriteHeader(packet.GetBuffer().AsSpan(0, headLength), length, opCode, rpcId, peerId);
            return packet;
        }
        catch
        {
            packet.Return();
            throw;
        }
    }

    internal static void WriteHeader(Span<byte> header, int length, uint opCode, uint rpcId, UInt128 peerId)
    {
        // 全默认值的 Protobuf 消息可能没有包体，线上用 -1 表示空包。
        BinaryPrimitives.WriteInt32LittleEndian(header, length == 0 ? -1 : length);
        BinaryPrimitives.WriteUInt32LittleEndian(header[PacketLength..], opCode);
        BinaryPrimitives.WriteUInt32LittleEndian(header[RpcIdLocation..], rpcId);
        if (header.Length == InnerPacketHeadLength)
        {
            BinaryPrimitives.WriteUInt128LittleEndian(header[PeerIdLocation..], peerId);
        }
    }

    // 不同 Peer 的包头要改写，且同进程投递会原地修改 Position 和 Source。
    internal static NetworkPackStream Copy(ReadOnlySpan<byte> bytes)
    {
        var copy = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
        copy.Write(bytes);
        return copy;
    }

    internal static void CheckNotification(OpCodeIdStruct code, ProtocolScope scope)
    {
        var notification = scope == ProtocolScope.Outer
            ? code.Protocol is OpCodeType.OuterMessage or OpCodeType.OuterRoamingMessage
            : code.Protocol is OpCodeType.PeerMessage or OpCodeType.PeerRoamingMessage;
        if (code.Scope != scope || !notification)
        {
            throw new ArgumentException($"Expected a {scope} notification, got opcode {(uint)code}.");
        }
    }
}
