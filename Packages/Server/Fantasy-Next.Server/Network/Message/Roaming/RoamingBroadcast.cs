using System.Buffers.Binary;
using Fantasy.Collections.List;
using Fantasy.Collections;
using Fantasy.Network;
using Fantasy.Network.Message;
using Fantasy.Stream;

namespace Fantasy.Roaming;

/// <summary>
/// 跨 Gate 广播的包级操作。目标端把发给同一个 Gate 的接收者合成一个内网包，Gate 拆开后转给各自的客户端。
/// </summary>
/// <remarks>
/// 包体：接收者数量（4 字节）、外网协议号（4 字节）、消息体、接收者的 RoamingContext 地址（每个 16 字节）。
/// 名单放在最后：消息体的位置固定，只需要序列化一次，发给不同 Gate 的包只是末尾的名单不同。
/// </remarks>
internal static class RoamingBroadcast
{
    private const int CountOffset = Packet.InnerPacketHeadLength;
    private const int OpCodeOffset = CountOffset + sizeof(int);
    private const int BodyOffset = OpCodeOffset + sizeof(uint);
    // 包体里除了消息体和名单之外的固定部分。
    private const int FixedLength = BodyOffset - Packet.InnerPacketHeadLength;

    /// <summary>
    /// 目标端：gates 按 Gate 的 SceneId 分组，值是接收者的 RoamingContext 地址。消息按 AutoReturn 归还一次。
    /// </summary>
    public static void Send<T>(Scene scene, OneToManyList<uint, UInt128> gates, T message) where T : IMessage
    {
        var packStream = Pack(scene, message);
        var prefixLength = (int)packStream.Position;
        // 一个包最多带多少个接收者；名单太长就拆成多个包。
        var batchSize = (Config.Network.MaxMessageSize - FixedLength - (prefixLength - BodyOffset)) / Packet.PeerIdLength;

        if (batchSize < 1)
        {
            packStream.Return();
            throw new Exception($"Message content exceeds {Config.Network.MaxMessageSize} bytes");
        }

        var remaining = 0;

        foreach (var (_, recipients) in gates)
        {
            remaining += (recipients.Count + batchSize - 1) / batchSize;
        }

        var prefix = packStream.GetBuffer().AsSpan(0, prefixLength);

        foreach (var (_, recipients) in gates)
        {
            var gate = recipients[0];

            if (!scene.TryGetPeerSession(ref gate, out var peerSession))
            {
                // 这个 Gate 已经下线：跳过它的包，其他 Gate 照常发。它排在最后时原包没人用，在这里归还。
                remaining -= (recipients.Count + batchSize - 1) / batchSize;

                if (remaining == 0)
                {
                    packStream.Return();
                }

                continue;
            }

            for (var start = 0; start < recipients.Count; start += batchSize)
            {
                var count = Math.Min(batchSize, recipients.Count - start);
                // 最后一个包直接用原包，在它后面追加名单；之后 prefix 不能再读。
                var batch = --remaining == 0 ? packStream : NetworkBufferPool.Rent(NetworkStreamSource.Pack, prefix);
                var list = batch.GetSpan(count * Packet.PeerIdLength);

                for (var i = 0; i < count; i++)
                {
                    BinaryPrimitives.WriteUInt128LittleEndian(list.Slice(i * Packet.PeerIdLength), recipients[start + i]);
                }

                batch.Advance(count * Packet.PeerIdLength);

                var header = batch.GetBuffer().AsSpan(0, BodyOffset);
                BinaryPrimitives.WriteInt32LittleEndian(header, (int)batch.Position - Packet.InnerPacketHeadLength);
                BinaryPrimitives.WriteInt32LittleEndian(header.Slice(CountOffset), count);
                peerSession.Send(batch);
            }
        }
    }

    /// <summary>
    /// 打出所有包共用的部分：包头里除长度以外的字段、外网协议号、消息体。长度和接收者数量每个包各自填。
    /// </summary>
    private static NetworkPackStream Pack<T>(Scene scene, T message) where T : IMessage
    {
        var packStream = NetworkBufferPool.Rent(NetworkStreamSource.Pack, BodyOffset);

        try
        {
            // 发给客户端的消息体保持 ProtoBuf，Gate 才能原样转给客户端。
            scene.ProtoBufSerialize.Serialize(typeof(T), message, packStream);

            if (packStream.Length < packStream.Position)
            {
                // 空消息体时长度还没到当前位置。先把长度推过去（会清零中间的空隙），再写包头，包头才不会被后面的写入清掉。
                packStream.SetLength(packStream.Position);
            }

            var header = packStream.GetBuffer().AsSpan(0, BodyOffset);
            BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(Packet.PacketLength), FrameworkOpCode.RoamingBroadcast);
            BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(Packet.RpcIdLocation), 0);
            BinaryPrimitives.WriteUInt128LittleEndian(header.Slice(Packet.PeerIdLocation), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(OpCodeOffset), message.OpCode());
            return packStream;
        }
        catch
        {
            packStream.Return();
            throw;
        }
        finally
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }
        }
    }

    /// <summary>
    /// Gate 端：拆开一个广播包，把消息转给名单里当前在线的客户端，它们共用同一个外网包。不接管 parsed 的所有权。
    /// </summary>
    public static void Forward(Scene scene, NetworkPackStream parsed)
    {
        var data = parsed.GetBuffer().AsSpan((int)parsed.Position, (int)(parsed.Length - parsed.Position));

        if (data.Length < FixedLength)
        {
            Log.Error($"Invalid roaming broadcast packet: body length {data.Length}.");
            return;
        }

        var count = BinaryPrimitives.ReadInt32LittleEndian(data);
        var opCode = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(sizeof(int)));
        var bodyLength = data.Length - FixedLength - (long)count * Packet.PeerIdLength;

        if (count <= 0 || bodyLength < 0 || opCode >> 31 != (uint)ProtocolScope.Outer)
        {
            Log.Error($"Invalid roaming broadcast packet: count {count}, body length {data.Length}, opCode {opCode}.");
            return;
        }

        using var lease = ListPool<Session>.Rent(out var targets);
        var recipients = data.Slice(FixedLength + (int)bodyLength);

        for (var i = 0; i < count; i++)
        {
            var peerId = BinaryPrimitives.ReadUInt128LittleEndian(recipients.Slice(i * Packet.PeerIdLength));

            // 和单发一样按地址找 RoamingContext；客户端已经离线或者换了 Gate 的直接跳过。
            if (scene.TryGetEntity(peerId, out var entity) && entity is RoamingContext { Session: { IsDisposed: false } session })
            {
                targets.Add(session);
            }
        }

        if (targets.Count == 0)
        {
            return;
        }

        var packStream = NetworkBufferPool.Rent(NetworkStreamSource.Pack, Packet.OuterPacketHeadLength);
        packStream.Write(data.Slice(FixedLength, (int)bodyLength));

        var header = packStream.GetBuffer().AsSpan(0, Packet.OuterPacketHeadLength);
        // 空包体用 -1 表示，和打包器的约定一致。
        BinaryPrimitives.WriteInt32LittleEndian(header, bodyLength == 0 ? -1 : (int)bodyLength);
        BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(Packet.PacketLength), opCode);
        BinaryPrimitives.WriteUInt32LittleEndian(header.Slice(Packet.RpcIdLocation), 0);
        Session.Broadcast(targets, packStream);
    }
}
