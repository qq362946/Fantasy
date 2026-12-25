using System.Buffers.Binary;
using Fantasy.Collections;
using Fantasy.Exceptions;
using Fantasy.IdFactory;
using Fantasy.Network;
using Fantasy.Network.Message;
using Fantasy.Stream;

namespace Fantasy.Roaming;

/// <summary>Gate 逐人校验广播时可用的路由信息。ExpectedSession 为 0 表示发给当前连接。</summary>
public readonly record struct RoamingBroadcastInfo(UInt128 SourceScene, int RoamingType, uint OpCode, UInt128 ExpectedSession);

public sealed partial class RoamingScheduler
{
    private readonly record struct Recipient(UInt128 Owner, UInt128 Control, UInt128 Session, int RoamingType);

    // Inner 包头的 PeerId 存源 Scene。包体为接收者数量、接收者列表和一个完整的 Outer 包。
    private const int ControlOffset = Packet.PeerIdLength;
    private const int SessionOffset = ControlOffset + Packet.PeerIdLength;
    private const int TypeOffset = SessionOffset + Packet.PeerIdLength;
    private const int RecipientSize = TypeOffset + sizeof(int);

    /// <summary>Gate 端在路由匹配后同步调用。返回 false 只跳过当前接收者。</summary>
    public Func<RoamingContext, RoamingBroadcastInfo, bool> BroadcastFilter { get; set; }

    /// <summary>
    /// 向本 Scene 的多个 Terminus 所属的客户端推送同一份消息。按 RoamingContext 去重，
    /// 每个 Gate 发送一份，超过内网包长时按接收者拆批。返回提交的目标数，不等待回执。
    /// 可传入绑定的 Session.PeerId 选择器锁定原连接；提供选择器时，返回 0 表示跳过。
    /// </summary>
    public int Broadcast(IEnumerable<Terminus> recipients, IMessage message, Func<Terminus, UInt128> sessionKey = null)
    {
        using var packet = new BroadcastPacket(message, ProtocolScope.Outer);
        using var groupsLease = OneToManyListPool<uint, Recipient>.Rent(out var groups);
        using var seenLease = HashSetPool<UInt128>.Rent(out var seen);
        foreach (var terminus in recipients)
        {
            if (terminus is not { IsDisposed: false })
            {
                continue;
            }
            if (terminus.Scene != scene)
            {
                throw new ArgumentException("All termini must belong to the sending Scene.", nameof(recipients));
            }

            var owner = terminus.OwnerPeerId;
            var expected = sessionKey?.Invoke(terminus) ?? 0;
            if ((sessionKey != null && expected == 0) || !seen.Add(owner))
            {
                continue;
            }
            groups.Add(PeerIdStruct.GetSceneId(owner), new Recipient(owner, terminus.PeerId, expected, terminus.RoamingType));
        }

        if (groups.Count == 0)
        {
            return 0;
        }

        var bytes = packet.GetPacket(scene).SendBuffer.AsSpan();
        var limit = (Config.Network.MaxMessageSize - sizeof(int) - bytes.Length) / RecipientSize;
        if (limit < 1)
        {
            throw new ArgumentException($"Broadcast with one recipient exceeds {Config.Network.MaxMessageSize} bytes.", nameof(message));
        }

        foreach (var (_, targets) in groups)
        {
            var owner = targets[0].Owner;
            var peer = scene.GetPeerSession(ref owner);
            for (var index = 0; index < targets.Count;)
            {
                var count = Math.Min(limit, targets.Count - index);
                peer.Send(PackBroadcast(targets, index, count, bytes));
                index += count;
            }
        }
        return seen.Count;
    }

    private NetworkPackStream PackBroadcast(IReadOnlyList<Recipient> targets, int start, int count, ReadOnlySpan<byte> outer)
    {
        var bodySize = sizeof(int) + count * RecipientSize + outer.Length;
        var size = checked(Packet.InnerPacketHeadLength + bodySize);
        var packet = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
        try
        {
            var data = packet.GetSpan(size);
            Packet.WriteHeader(data[..Packet.InnerPacketHeadLength], bodySize, FrameworkOpCode.RoamingBroadcast, 0, scene.PeerId);
            data = data[Packet.InnerPacketHeadLength..];
            BinaryPrimitives.WriteInt32LittleEndian(data, count);
            data = data[sizeof(int)..];
            for (var i = start; i < start + count; ++i)
            {
                var target = targets[i];
                BinaryPrimitives.WriteUInt128LittleEndian(data, target.Owner);
                BinaryPrimitives.WriteUInt128LittleEndian(data[ControlOffset..], target.Control);
                BinaryPrimitives.WriteUInt128LittleEndian(data[SessionOffset..], target.Session);
                BinaryPrimitives.WriteInt32LittleEndian(data[TypeOffset..], target.RoamingType);
                data = data[RecipientSize..];
            }
            outer.CopyTo(data);
            packet.Advance(size);
            return packet;
        }
        catch
        {
            packet.Return();
            throw;
        }
    }

    internal void ForwardBroadcast(NetworkPackStream packet)
    {
        // TCP 解析后的 Position 是 0，同进程投递时 Position 在内网包头之后。
        ReadOnlySpan<byte> data = packet.GetBuffer().AsSpan((int)packet.Position, (int)(packet.Length - packet.Position));
        if (!BinaryPrimitives.TryReadInt32LittleEndian(data, out var count) || count <= 0 ||
            count > (data.Length - sizeof(int) - Packet.OuterPacketHeadLength) / RecipientSize)
        {
            throw new PacketParserException($"Invalid broadcast recipient count {count}, body length {data.Length}.");
        }
        data = data[sizeof(int)..];
        var outer = data[(count * RecipientSize)..];
        var length = BinaryPrimitives.ReadInt32LittleEndian(outer);
        var opCode = BinaryPrimitives.ReadUInt32LittleEndian(outer[Packet.PacketLength..]);
        var rpcId = BinaryPrimitives.ReadUInt32LittleEndian(outer[Packet.RpcIdLocation..]);
        var bodySize = outer.Length - Packet.OuterPacketHeadLength;
        if (length != (bodySize == 0 ? -1 : bodySize) || rpcId != 0)
        {
            throw new PacketParserException($"Invalid broadcast outer packet: length={length}, bodySize={bodySize}, rpcId={rpcId}.");
        }
        Packet.CheckNotification(opCode, ProtocolScope.Outer);

        // 分发器在本方法返回后释放接收引用。各连接共享剩余的完整外网帧，不能再移动游标。
        packet.Position = packet.Length - outer.Length;

        for (var i = 0; i < count; ++i)
        {
            var owner = BinaryPrimitives.ReadUInt128LittleEndian(data);
            var control = BinaryPrimitives.ReadUInt128LittleEndian(data[ControlOffset..]);
            var expected = BinaryPrimitives.ReadUInt128LittleEndian(data[SessionOffset..]);
            var type = BinaryPrimitives.ReadInt32LittleEndian(data[TypeOffset..]);
            data = data[RecipientSize..];

            if (scene.GetEntity(owner) is not RoamingContext context ||
                context.Session is not { IsDisposed: false } session ||
                (expected != 0 && expected != session.PeerId) ||
                !context.MatchesBroadcast(type, packet.PeerId, control))
            {
                continue;
            }

            var info = new RoamingBroadcastInfo(packet.PeerId, type, opCode, expected);
            try
            {
                if (BroadcastFilter == null || BroadcastFilter(context, info))
                {
                    session.Send(packet.Retain());
                }
            }
            catch (Exception e)
            {
                // 单个业务校验或连接的异常不应使整个 Gate 的内网连接断开。
                Log.Error(e);
            }
        }
    }
}
