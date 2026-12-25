using System.Buffers;
using System.Buffers.Binary;
using System.Net;
using System.Reflection;
using Fantasy.DataStructure.Dictionary;
using Fantasy.IdFactory;
using Fantasy.Network;
using Fantasy.Network.Message;
using Fantasy.Roaming;
using Fantasy.Serialize;
using Fantasy.Stream;
using Fantasy.Tasks;
using Xunit;

namespace Fantasy.Tests;

public sealed partial class BroadcastTests
{
    private const int RouteType = 42;
    private const uint Code = (OpCodeType.OuterRoamingMessage << 23) | 123;
    private readonly Scene _source;

    public BroadcastTests()
    {
        typeof(Config).GetField("_fantasyConfig", BindingFlags.NonPublic | BindingFlags.Static)!
            .SetValue(null, new FantasyConfig());
        _source = CreateScene(1);
    }

    [Fact]
    public void SingleSessionTransfersTheOnlyReferenceAndReturnsMessageOnce()
    {
        var target = new Channel(_source);
        var message = new Push();
        Assert.Equal(1, Session.Broadcast(new List<Session> { target.Connection }, message));
        Assert.Equal((1, 1), (message.Writes, message.Disposals));
        Assert.Equal(1, target.ReferencesAtSend);
        var queued = Assert.Single(target.Packets);
        Assert.True(queued.IsRented);
        AssertOuter(queued, message.Body);
        queued.Return();
        Assert.False(queued.IsRented);
    }

    [Fact]
    public void SingleSessionSkipsMissingTargetsAndRejectsInnerChannelsBeforeEncoding()
    {
        var closed = new Channel(_source);
        closed.Connection.Dispose();
        foreach (var session in new Session[] { null, closed.Connection })
        {
            var message = new Push();
            Assert.Equal(0, Session.Broadcast(new[] { session }, message));
            Assert.Equal((0, 1), (message.Writes, message.Disposals));
        }
        var inner = new Channel(_source, NetworkTarget.Inner);
        var invalid = new Push();
        var error = Assert.Throws<ArgumentException>(() => Session.Broadcast(new[] { inner.Connection }, invalid));
        Assert.Equal("sessions", error.ParamName);
        Assert.Equal((0, 1), (invalid.Writes, invalid.Disposals));
        Assert.Empty(inner.Packets);
    }

    [Fact]
    public void SinglePeerEncodesIntoTheQueuedPacketWithoutCopyOrCallback()
    {
        var link = Connect(2);
        UInt128 id = new PeerIdStruct(1, 2, 83);
        var msg = RouteChangedMessage.Create();
        msg.Epoch = 73;
        var next = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
        next.Return();
        Assert.Equal(1, _source.PeerMessenger.Broadcast(new[] { id }, msg));
        Assert.False(msg.IsRented);
        Assert.Empty(Field<System.Collections.IDictionary>(_source.PeerMessenger, "_requestCallback"));
        var queued = Assert.Single(link.Packets);
        Assert.Same(next, queued);
        Assert.Equal(1, queued.References);
        queued.ToUnpacked();
        Assert.Equal(id, queued.PeerId);
        Assert.Equal(0u, queued.RpcId);
        Assert.Equal(73u, MemoryPackSerialize.Deserialize<RouteChangedMessage>(queued).Epoch);
        queued.Return();
        Assert.False(queued.IsRented);
    }

    [Fact]
    public void SinglePeerRejectsZeroAndPreservesManualOwnership()
    {
        var invalid = RouteChangedMessage.Create();
        Assert.Throws<ArgumentOutOfRangeException>(() => _source.PeerMessenger.Broadcast(new UInt128[] { 0 }, invalid));
        Assert.False(invalid.IsRented);

        var link = Connect(2);
        UInt128 id = new PeerIdStruct(1, 2, 84);
        using var manual = RouteChangedMessage.Create(false);
        Assert.Equal(1, _source.PeerMessenger.Broadcast(new List<UInt128> { id }, manual));
        Assert.True(manual.IsRented);
        Assert.Single(link.Packets).Return();
    }

    [Fact]
    public void BroadcastContinuesAfterTheMiddleSessionThrows()
    {
        var first = new Channel(_source);
        var failed = new Channel(_source) { SendError = new IOException("connection closed") };
        var last = new Channel(_source);
        var push = new Push();
        var errors = new List<(Session, Exception)>();

        var count = Session.Broadcast([first.Connection, failed.Connection, last.Connection], push,
            (session, error) => errors.Add((session, error)));

        Assert.Equal(2, count);
        Assert.Equal((failed.Connection, failed.SendError), Assert.Single(errors));
        Assert.Empty(failed.Packets);
        Assert.Equal((1, 1), (push.Writes, push.Disposals));
        var packet = Assert.Single(first.Packets);
        Assert.Same(packet, Assert.Single(last.Packets));
        Assert.Equal(2, packet.References);
        packet.Return();
        AssertOuter(packet, push.Body);
        packet.Return();
        Assert.False(packet.IsRented);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedSessionIsNotRetriedOrCounted(bool single)
    {
        var failed = new Channel(_source) { SendError = new IOException() };
        var push = new Push { AutoReturn = false };
        var errors = new List<Exception>();
        var next = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
        next.Return();
        Session[] targets = single ? [failed.Connection] : [failed.Connection, failed.Connection];

        Assert.Equal(0, Session.Broadcast(targets, push, (_, error) => errors.Add(error)));
        Assert.Same(failed.SendError, Assert.Single(errors));
        Assert.Equal(single ? 1 : 2, failed.ReferencesAtSend);
        Assert.Equal((1, 0), (push.Writes, push.Disposals));
        Assert.False(next.IsRented);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BroadcastContinuesWithDefaultLoggingOrThrowingCallback(bool useCallback)
    {
        var failed = new Channel(_source) { SendError = new IOException() };
        var last = new Channel(_source);
        var targets = new[] { failed.Connection, last.Connection };
        var push = new Push();
        var logger = typeof(Log).GetField("_logCore", BindingFlags.Static | BindingFlags.NonPublic)!;
        var previous = logger.GetValue(null);
        try
        {
            Log.Initialize("1", "Test");
            var count = useCallback
                ? Session.Broadcast(targets, push, (_, _) => throw new InvalidOperationException("callback"))
                : Session.Broadcast(targets, push);
            Assert.Equal(1, count);
            var packet = Assert.Single(last.Packets);
            Assert.Equal(1, packet.References);
            packet.Return();
        }
        finally
        {
            logger.SetValue(null, previous);
        }
    }

    [Fact]
    public void BroadcastDoesNotReportBatchErrorsAsConnectionFailures()
    {
        var a = new Channel(_source);
        var b = new Channel(_source);
        var other = new Channel(CreateScene(2));
        var errors = new List<Exception>();
        void OnError(Session session, Exception error) => errors.Add(error);
        foreach (var targets in new[] { new[] { a.Connection }, new[] { a.Connection, b.Connection } })
        {
            var fault = new Push { Body = null };
            Assert.Throws<InvalidDataException>(() => Session.Broadcast(targets, fault, OnError));
            Assert.Equal((1, 1), (fault.Writes, fault.Disposals));
        }
        Assert.Empty(a.Packets);
        Assert.Empty(b.Packets);
        var push = new Push();
        Assert.Throws<ArgumentException>(() => Session.Broadcast([a.Connection, other.Connection], push, OnError));
        Assert.Empty(errors);
        Assert.Empty(other.Packets);
        Assert.Equal((1, 1), (push.Writes, push.Disposals));
        var packet = Assert.Single(a.Packets);
        Assert.Equal(1, packet.References);
        packet.Return();
    }

    [Fact]
    public void SessionBroadcastSharesOnePacketUntilLastConsumerReturns()
    {
        var a = new Channel(_source);
        var b = new Channel(_source);
        var closed = new Channel(_source);
        closed.Connection.Dispose();
        var message = new Push();
        Assert.Equal(2, Session.Broadcast([a.Connection, closed.Connection, b.Connection, a.Connection], message));
        Assert.Equal((1, 1), (message.Writes, message.Disposals));
        var first = Assert.Single(a.Packets);
        var second = Assert.Single(b.Packets);
        Assert.Same(first, second);
        Assert.Equal(2, first.References);
        NetworkBufferPool.Return(first);
        Assert.True(second.IsRented);
        Assert.Equal(1, second.References);
        AssertOuter(second, message.Body);
        second.Return();
        Assert.False(second.IsRented);
        var reused = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
        Assert.Same(first, reused);
        Assert.Equal(1, reused.References);
        Assert.Equal(0, reused.Position);
        reused.Return();
        Assert.Empty(closed.Packets);
    }

    [Fact]
    public void MessageOwnershipIncludesEmptyAndExceptionalPaths()
    {
        var empty = new Push();
        Assert.Equal(0, Session.Broadcast([], empty));
        Assert.Equal((0, 1), (empty.Writes, empty.Disposals));
        var manual = new Push { AutoReturn = false, Body = [] };
        var channel = new Channel(_source);
        Assert.Equal(1, Session.Broadcast([channel.Connection], manual));
        Assert.Equal(0, manual.Disposals);
        var packet = Assert.Single(channel.Packets);
        AssertOuter(packet, []);
        packet.Return();
        var fault = new Push { Body = null };
        Assert.Throws<InvalidDataException>(() => Session.Broadcast([channel.Connection], fault));
        Assert.Equal(1, fault.Disposals);
        var response = PeerResponse.Create();
        Assert.Throws<ArgumentException>(() => _source.PeerMessenger.Broadcast([1], response));
        Assert.False(response.IsRented);
        var invalid = RouteChangedMessage.Create();
        Assert.Throws<ArgumentOutOfRangeException>(() => _source.PeerMessenger.Post(0, invalid));
        Assert.False(invalid.IsRented);
    }

    [Fact]
    public async Task QueuedPacketsSurviveImmediateMessageAndTemplateReuse()
    {
        var link = Connect(2);
        UInt128 a = new PeerIdStruct(1, 2, 8);
        UInt128 b = new PeerIdStruct(1, 2, 9);
        var original = RouteChangedMessage.Create();
        original.Epoch = 123;
        Assert.Equal(2, _source.PeerMessenger.Broadcast([a, b], original));
        Assert.False(original.IsRented);

        // 同线程立刻复用刚归还的消息和编码模板，模拟网络发送滞后于业务线程。
        using (var next = RouteChangedMessage.Create())
        {
            Assert.Same(original, next);
            next.Epoch = 456;
            var scratch = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
            Assert.DoesNotContain(scratch, link.Packets);
            scratch.GetBuffer().AsSpan().Fill(0xCC);
            scratch.Return();
        }

        await Task.Yield();
        Assert.Equal(2, link.Packets.Count);
        for (var i = 0; i < link.Packets.Count; ++i)
        {
            var queued = link.Packets[i];
            Assert.True(queued.IsRented);
            queued.ToUnpacked();
            Assert.Equal(i == 0 ? a : b, queued.PeerId);
            Assert.Equal(123u, MemoryPackSerialize.Deserialize<RouteChangedMessage>(queued).Epoch);
            queued.Return();
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1024)]
    public void SingleSendAndRoamingRepackPreserveWireBytes(int size)
    {
        using var outer = new OuterPacketParser();
        var client = new Channel(_source);
        var server = new Channel(_source, NetworkTarget.Inner);
        UInt128 peer = new PeerIdStruct(1, 2, 37);
        uint rpc = 0x01020304;
        var push = new Push { Body = Enumerable.Repeat((byte)0xAB, size).ToArray() };
        client.Connection.Send(push, rpc);
        var direct = Assert.Single(client.Packets);
        Assert.Equal((1, 1), (push.Writes, push.Disposals));
        var wire = direct.GetBuffer().AsMemory(0, (int)direct.Position);
        var expected = wire.ToArray();
        Assert.Equal(size == 0 ? -1 : size, BinaryPrimitives.ReadInt32LittleEndian(expected));
        Assert.Equal(Code, BinaryPrimitives.ReadUInt32LittleEndian(expected.AsSpan(4)));
        Assert.Equal(rpc, BinaryPrimitives.ReadUInt32LittleEndian(expected.AsSpan(8)));
        Assert.Equal(push.Body, expected[12..]);
        Assert.True(outer.Parse(ref wire, out var parsed));
        var forwarded = RoamingPacket.RepackInner(parsed, rpc, peer);
        var second = new Push { Body = push.Body };
        server.Connection.Send(second, peer, rpc);
        var fromInner = Assert.Single(server.Packets);
        Assert.Equal((1, 1), (second.Writes, second.Disposals));
        Assert.Equal(fromInner.GetBuffer().AsSpan(0, (int)fromInner.Position).ToArray(),
            forwarded.GetBuffer().AsSpan(0, (int)forwarded.Position).ToArray());
        forwarded.ToUnpacked();
        Assert.Equal(peer, forwarded.PeerId);
        var roundTrip = RoamingPacket.RepackOuter(forwarded, rpc);
        Assert.Equal(expected, roundTrip.GetBuffer().AsSpan(0, (int)roundTrip.Position).ToArray());
        foreach (var packet in new[] { direct, parsed, forwarded, fromInner, roundTrip }) packet.Return();
    }

    [Fact]
    public async Task PeerBroadcastAndPostSkipPendingAndSendKeepsItsCallback()
    {
        var peer = Connect(2);
        UInt128 a = new PeerIdStruct(1, 2, 9);
        UInt128 b = new PeerIdStruct(1, 2, 10);
        var message = RouteChangedMessage.Create();
        message.Epoch = 79;
        var messenger = _source.PeerMessenger;
        Assert.Equal(2, messenger.Broadcast([a, b, a], message));
        Assert.False(message.IsRented);
        Assert.Equal(2, peer.Packets.Count);
        foreach (var (packet, target) in peer.Packets.Zip(new[] { a, b }))
        {
            packet.ToUnpacked();
            Assert.Equal(target, packet.PeerId);
            Assert.Equal(0u, packet.RpcId);
            Assert.Equal(79u, MemoryPackSerialize.Deserialize<RouteChangedMessage>(packet).Epoch);
            packet.Return();
        }
        messenger.Post(a, RouteChangedMessage.Create());
        Assert.Equal(0u, peer.LastRpc);
        Assert.Empty(Field<System.Collections.IDictionary>(messenger, "_requestCallback"));
        var pending = messenger.Send(a, RouteChangedMessage.Create());
        Assert.NotEqual(0u, peer.LastRpc);
        Assert.False(pending.IsCompleted);
        messenger.OnResponse(peer.LastRpc, PeerResponse.Create());
        Assert.True(pending.IsCompleted);
        await pending;
    }

    [Fact]
    public void PeerHandlerOnlyAcknowledgesNonzeroRpcIncludingMissingTargets()
    {
        var channel = new Channel(_source, NetworkTarget.Inner);
        var target = new Terminus(_source, 1, RouteType, 2);
        var handler = new Receiver();
        var dispatcher = new MessageDispatcher();
        Set(dispatcher, "_peerMessageHandlerDictionary",
            new UInt32FrozenDictionary<Func<Session, IEntity, uint, NetworkPackStream, FTask>>(
                [FrameworkOpCode.RouteChangedMessage], [(s, entity, rpc, stream) =>
                    handler.Handle(s, entity, rpc, MemoryPackSerialize.Deserialize<RouteChangedMessage>(stream))]));
        var scheduler = new InnerMessageScheduler(_source, dispatcher, _source.PeerMessenger);
        foreach (var id in new[] { target.PeerId, (UInt128)123 })
        {
            foreach (var rpc in new uint[] { 0, 8 })
            {
                channel.LastRpc = 99;
                var packet = Packet.Pack(_source, NetworkTarget.Inner, typeof(RouteChangedMessage), new RouteChangedMessage(), rpc, id);
                packet.ToUnpacked();
                scheduler.Scheduler(channel.Connection, packet);
                Assert.Equal(rpc == 0 ? 99u : rpc, channel.LastRpc);
            }
        }
        Assert.Equal(2, handler.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoGatesShareOneEncodingAndValidateEachTarget(bool local)
    {
        var gate = CreateScene(2);
        var other = CreateScene(3);
        var link = Connect(2);
        var link2 = Connect(3);
        var a = Attach(gate, 1);
        var b = Attach(gate, 2);
        var c = Attach(other, 3);
        var d = Attach(other, 4);
        var message = new Push { Body = new byte[2048] };
        message.Body[^1] = 123;
        int checks = 0;
        gate.RoamingScheduler.BroadcastFilter = (context, info) =>
        {
            checks++;
            Assert.Equal(_source.PeerId, info.SourceScene);
            Assert.Equal(RouteType, info.RoamingType);
            Assert.Equal(Code, info.OpCode);
            return context.RoamingId != 2;
        };
        Assert.Equal(4, _source.RoamingScheduler.Broadcast([a.Terminus, b.Terminus, a.Terminus, c.Terminus, d.Terminus], message));
        Assert.Equal((1, 1), (message.Writes, message.Disposals));
        d.Route.ControlPeerId++;
        Deliver(gate, Assert.Single(link.Packets), local);
        Deliver(other, Assert.Single(link2.Packets), local);
        Assert.Equal(2, checks);
        AssertOuter(Assert.Single(a.Channel.Packets), message.Body);
        Assert.Empty(b.Channel.Packets);
        AssertOuter(Assert.Single(c.Channel.Packets), message.Body);
        Assert.Empty(d.Channel.Packets);
    }

    [Fact]
    public void LocalPeerQueuePreservesOrderAcrossRepeatedPoolRentals()
    {
        SynchronizationContext.Run(async () =>
        {
            var context = (SynchronizationContext)System.Threading.SynchronizationContext.Current!;
            _source.Context = context;
            var gate = CreateScene(2);
            gate.Context = context;
            var a = Attach(gate, 1);
            var b = Attach(gate, 2);
            var peer = new PeerSession(_source, 2);
            Field<PeerSession[]>(_source, "_peerSessions")[2] = peer;
            peer.ConnectLocal(gate, context);
            for (byte i = 0; i < 64; i++)
            {
                var message = new Push { Body = [i] };
                Assert.Equal(2, _source.RoamingScheduler.Broadcast([a.Terminus, b.Terminus], message));
                message.Body[0] = 255;
            }
            await Task.Yield();
            foreach (var channel in new[] { a.Channel, b.Channel })
            {
                Assert.Equal(64, channel.Packets.Count);
                for (byte i = 0; i < 64; i++)
                {
                    AssertOuter(channel.Packets[i], [i]);
                    channel.Packets[i].Return();
                }
            }
            peer.Dispose();
            await Task.Yield();
        });
    }

    [Fact]
    public void BroadcastSplitsAtInnerLimitAndRejectsStaleSessions()
    {
        var gate = CreateScene(2);
        var link = Connect(2);
        var a = Attach(gate, 1);
        var b = Attach(gate, 2);
        var c = Attach(gate, 3);
        Config.Network.MaxMessageSize = 68; // count + one recipient + empty outer frame
        var message = new Push { Body = [] };
        Assert.Equal(2, _source.RoamingScheduler.Broadcast([a.Terminus, b.Terminus, c.Terminus], message,
            t => t == a.Terminus ? a.Channel.Connection.PeerId : t == b.Terminus ? (UInt128)123 : 0));
        Assert.Equal(2, link.Packets.Count);
        foreach (var packet in link.Packets)
        {
            Deliver(gate, packet, false);
        }
        Assert.Equal((1, 1), (message.Writes, message.Disposals));
        AssertOuter(Assert.Single(a.Channel.Packets), []);
        Assert.Empty(b.Channel.Packets);
        Assert.Empty(c.Channel.Packets);
        var tooLarge = new Push();
        Assert.Throws<ArgumentException>(() => _source.RoamingScheduler.Broadcast([a.Terminus], tooLarge));
        Assert.Equal(1, tooLarge.Disposals);
        Assert.Equal(2, link.Packets.Count);
    }

    [Fact]
    public void TruncatedBatchIsReturnedWithoutPartialDelivery()
    {
        var gate = CreateScene(2);
        var link = Connect(2);
        var a = Attach(gate, 1);
        _source.RoamingScheduler.Broadcast([a.Terminus], new Push());
        var packet = Assert.Single(link.Packets);
        BinaryPrimitives.WriteInt32LittleEndian(packet.GetBuffer().AsSpan(Packet.InnerPacketHeadLength), int.MaxValue);
        Assert.Throws<Exceptions.PacketParserException>(() => Deliver(gate, packet, true));
        Assert.False(packet.IsRented);
        Assert.Empty(a.Channel.Packets);
    }

    private static NetworkPackStream Deliver(Scene gate, NetworkPackStream packet, bool local)
    {
        if (local)
        {
            packet.ToUnpacked();
        }
        else
        {
            using var parser = new InnerPacketParser();
            var bytes = packet.GetBuffer().AsMemory(0, (int)packet.Position);
            var head = bytes[..5];
            var rest = bytes[5..];
            Assert.False(parser.Parse(ref head, out _));
            Assert.True(parser.Parse(ref rest, out var parsed));
            Assert.True(rest.IsEmpty);
            packet.Return();
            packet = parsed;
        }
        new InnerMessageScheduler(gate, null, null).Scheduler(null, packet);
        return packet;
    }

    private static void AssertOuter(NetworkPackStream packet, byte[] body)
    {
        var bytes = packet.SendBuffer.ToArray();
        Assert.Equal(body.Length == 0 ? -1 : body.Length, BinaryPrimitives.ReadInt32LittleEndian(bytes));
        Assert.Equal(Code, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(8)));
        Assert.Equal(body, bytes[Packet.OuterPacketHeadLength..]);
    }

    // 测试通道保留实际发送缓冲区，不启动宿主或数据库。
    private static Scene CreateScene(uint id)
    {
        var scene = new Scene();
        Set(scene, "PeerId", (UInt128)new PeerIdStruct(1, id));
        Set(scene, "PeerIdFactory", new PeerIdFactory(1, id));
        Set(scene, "RoamingScheduler", new RoamingScheduler(scene));
        Set(scene, "PeerMessenger", new PeerMessenger(scene));
        var serializer = new ProtoBufSerialize();
        Set(serializer, "_serializes", new RuntimeTypeHandleFrozenDictionary<Action<IBufferWriter<byte>, IMessage>>(
            [typeof(Push).TypeHandle], [(buffer, value) =>
            {
                var push = (Push)value;
                push.Writes++;
                if (push.Body == null) throw new InvalidDataException();
                buffer.Write(push.Body);
            }]));
        Set(scene, "ProtoBufSerialize", serializer);
        return scene;
    }

    private (Channel Channel, Terminus Terminus, RoamingRoute Route) Attach(Scene gate, long id)
    {
        var channel = new Channel(gate);
        var context = new RoamingContext(gate, id, channel.Connection);
        var terminus = new Terminus(_source, id, RouteType, context.PeerId);
        var route = new RoamingRoute
        {
            State = RoamingRouteState.Active, ScenePeerId = _source.PeerId,
            ControlPeerId = terminus.PeerId, RoamingType = RouteType
        };
        Field<Dictionary<int, RoamingRoute>>(context, "_routes").Add(RouteType, route);
        return (channel, terminus, route);
    }

    private Channel Connect(uint id)
    {
        var channel = new Channel(_source);
        var peer = new PeerSession(_source, id);
        Set(peer, "_network", channel);
        Field<PeerSession[]>(_source, "_peerSessions")[id] = peer;
        return channel;
    }

    private static T Field<T>(object instance, string name) =>
        (T)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance);

    private static void Set(object instance, string name, object value)
    {
        var type = instance.GetType();
        if (type.GetProperty(name) is { } property) property.SetValue(instance, value);
        else type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(instance, value);
    }

    private sealed class Push : IMessage
    {
        public bool IsRented { get; set; }
        public bool AutoReturn { get; init; } = true;
        public byte[] Body { get; init; } = [1, 2, 3];
        public int Writes;
        public int Disposals;
        public uint OpCode() => Code;
        public void Dispose() => Disposals++;
    }

    private sealed class Receiver : Peer<Terminus, RouteChangedMessage>
    {
        public int Calls;
        protected override async FTask Run(Terminus entity, RouteChangedMessage message)
        {
            Calls++;
            await FTask.CompletedTask;
        }
    }

    private sealed class Channel : INetworkChannel, IPeerNetwork
    {
        public Channel(Scene scene, NetworkTarget target = NetworkTarget.Outer)
        {
            Scene = scene;
            NetworkTarget = target;
            Connection = new Session(this, null, target);
        }
        public Session Connection { get; }
        public Exception SendError { get; init; }
        public List<NetworkPackStream> Packets { get; } = [];
        public uint LastRpc;
        public int ReferencesAtSend;
        public Scene Scene { get; }
        public bool IsDisposed { get; private set; }
        public NetworkTarget NetworkTarget { get; }
        public SynchronizationContext Context => null;
        public uint ChannelId => 1;
        public IServerNetwork Network => null;
        public EndPoint RemoteEndPoint => new IPEndPoint(IPAddress.Loopback, 1);
        public long LastReceiveTime => 0;
        public void Dispose() => IsDisposed = true;
        public void Send(NetworkPackStream packet)
        {
            ReferencesAtSend = packet.References;
            if (SendError != null)
            {
                packet.Return();
                throw SendError;
            }
            LastRpc = BinaryPrimitives.ReadUInt32LittleEndian(packet.SendBuffer.AsSpan(Packet.RpcIdLocation));
            Packets.Add(packet);
        }
    }
}
