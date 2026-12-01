using System.Buffers.Binary;
using Fantasy.Network.Message;
using Fantasy.Stream;

namespace Fantasy.Network;

/// <summary>
/// 漫游转发用到的包级操作：不反序列化消息体，只重写包头。
/// </summary>
internal static class RoamingPacket
{
    /// <summary>
    /// 把一个已解析的包重新打成发往内网的包：消息体原样复制，包头里的 rpcId 和 PeerId 换成新的。
    /// 不接管 parsed 的所有权。
    /// </summary>
    public static NetworkPackStream RepackInner(NetworkPackStream parsed, uint rpcId, UInt128 peerId)
    {
        var packed = Repack(parsed, rpcId, Packet.InnerPacketHeadLength);
        BinaryPrimitives.WriteUInt128LittleEndian(packed.GetBuffer().AsSpan(Packet.PeerIdLocation, Packet.PeerIdLength), peerId);
        return packed;
    }

    /// <summary>
    /// 把一个已解析的包重新打成发给客户端的包：消息体原样复制，包头里的 rpcId 换成新的；外网包头不带 PeerId。
    /// 不接管 parsed 的所有权。
    /// </summary>
    public static NetworkPackStream RepackOuter(NetworkPackStream parsed, uint rpcId)
    {
        return Repack(parsed, rpcId, Packet.OuterPacketHeadLength);
    }

    /// <summary>
    /// 复制消息体并写好内外网包头共有的部分（包体长度、协议编号、rpcId），headLength 是目标包头的长度。
    /// </summary>
    private static NetworkPackStream Repack(NetworkPackStream parsed, uint rpcId, int headLength)
    {
        var bodyLength = (int)(parsed.Length - parsed.Position);
        var packed = NetworkBufferPool.Rent(NetworkStreamSource.Pack, headLength);

        if (bodyLength > 0)
        {
            packed.Write(parsed.GetBuffer(), (int)parsed.Position, bodyLength);
        }
        else if (packed.Capacity < headLength)
        {
            packed.Capacity = headLength;
        }

        var header = packed.GetBuffer().AsSpan(0, headLength);
        // 空包体用 -1 表示，和打包器的约定一致。
        BinaryPrimitives.WriteInt32LittleEndian(header, bodyLength == 0 ? -1 : bodyLength);
        BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(Packet.PacketLength), parsed.ProtocolCode);
        BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(Packet.RpcIdLocation), rpcId);
        return packed;
    }

    /// <summary>
    /// 读取一个已打好的包的 rpcId；内外网包头里 rpcId 的位置相同。
    /// </summary>
    public static uint GetRpcId(NetworkPackStream packed)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(packed.GetBuffer().AsSpan(Packet.RpcIdLocation, Packet.RpcIdLength));
    }

    /// <summary>
    /// 改写一个已打好的内网包的目标 PeerId。
    /// </summary>
    public static void SetPeerId(NetworkPackStream packed, UInt128 peerId)
    {
        BinaryPrimitives.WriteUInt128LittleEndian(packed.GetBuffer().AsSpan(Packet.PeerIdLocation, Packet.PeerIdLength), peerId);
    }
}
