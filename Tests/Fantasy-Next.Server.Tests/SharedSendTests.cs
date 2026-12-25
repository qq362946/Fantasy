using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using Fantasy.Network;
using Fantasy.Network.KCP;
using Fantasy.Network.Message;
using Fantasy.Network.TCP;
using Fantasy.Network.WebSocket;
using Fantasy.Stream;
using Xunit;

namespace Fantasy.Tests;

public sealed partial class BroadcastTests
{
    [Fact]
    public void BufferPoolReusesTheLastStreamAndClearsOnlyIdleStreams()
    {
        NetworkBufferPool.Clear();
        var first = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
        var second = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
        second.WriteByte(42);
        first.Return();
        second.Return();

        var active = NetworkBufferPool.Rent(NetworkStreamSource.UnPack, Packet.InnerPacketHeadLength);
        Assert.Same(second, active);
        Assert.Equal(0, active.Length);
        Assert.Equal(Packet.InnerPacketHeadLength, active.Position);
        Assert.Equal(NetworkStreamSource.UnPack, active.Source);
        Assert.Equal(1, active.References);
        var idle = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
        Assert.Same(first, idle);
        idle.Return();

        NetworkBufferPool.Clear();
        Assert.False(idle.CanWrite);
        Assert.True(active.CanWrite);
        active.Return();
    }

    [Fact]
    public void BufferPoolHonorsTheThreadLimit()
    {
        NetworkBufferPool.Clear();
        var streams = Enumerable.Range(0, 1025)
            .Select(_ => NetworkBufferPool.Rent(NetworkStreamSource.Pack)).ToArray();
        foreach (var stream in streams) stream.Return();
        Assert.True(streams[^2].CanWrite);
        Assert.False(streams[^1].CanWrite);
        NetworkBufferPool.Clear();
        Assert.All(streams, stream => Assert.False(stream.CanWrite));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GateSharesOnlyOuterFrameUntilLastConnectionCompletes(bool local)
    {
        var gate = CreateScene(2);
        var link = Connect(2);
        var a = Attach(gate, 1);
        var b = Attach(gate, 2);
        var push = new Push();
        _source.RoamingScheduler.Broadcast([a.Terminus, b.Terminus], push);
        var incoming = Deliver(gate, Assert.Single(link.Packets), local);
        var first = Assert.Single(a.Channel.Packets);
        var second = Assert.Single(b.Channel.Packets);
        Assert.Same(incoming, first);
        Assert.Same(first, second);
        Assert.Equal(2, incoming.References);
        Assert.True(first.SendBuffer.Offset > 0);
        second.Return();
        Assert.True(first.IsRented);
        AssertOuter(first, push.Body);
        first.Return();
        Assert.False(incoming.IsRented);
    }

    [Fact]
    public void RejectingAllRecipientsReturnsIncomingPacket()
    {
        var gate = CreateScene(2);
        var link = Connect(2);
        var a = Attach(gate, 1);
        gate.RoamingScheduler.BroadcastFilter = (_, _) => false;
        _source.RoamingScheduler.Broadcast([a.Terminus], new Push());
        var incoming = Deliver(gate, Assert.Single(link.Packets), true);
        Assert.False(incoming.IsRented);
        Assert.Empty(a.Channel.Packets);
    }

    [Fact]
    public void FailedEnumerationReleasesOnlyTheProducer()
    {
        var a = new Channel(_source);
        var push = new Push();
        IEnumerable<Session> Targets()
        {
            yield return a.Connection;
            throw new InvalidOperationException();
        }
        Assert.Throws<InvalidOperationException>(() => Session.Broadcast(Targets(), push));
        Assert.Equal(1, push.Disposals);
        var packet = Assert.Single(a.Packets);
        Assert.Equal(1, packet.References);
        AssertOuter(packet, push.Body);
        packet.Return();
        Assert.False(packet.IsRented);
    }

    [Fact]
    public void KcpCanCompleteBeforeTheNextConsumerRetains()
    {
        var context = new SynchronizationContext();
        using var network = new KCPServerNetwork(_source, context);
        var endpoint = new IPEndPoint(IPAddress.Loopback, 1);
        using var channel = new KCPServerNetworkChannel(_source, context, 1, endpoint.Serialize(), endpoint, network);
        var other = new Channel(_source);
        var push = new Push();
        var kcp = Field<Session>(channel, "_session");
        Assert.Equal(2, Session.Broadcast([kcp, other.Connection], push));
        Assert.True(channel.Kcp.WaitSendCount > 0);
        var delayed = Assert.Single(other.Packets);
        Assert.Equal(1, delayed.References);
        AssertOuter(delayed, push.Body);
        delayed.Return();
    }

    [Fact]
    public void WebSocketCloseReleasesQueueButWaitsForInFlightWrite()
    {
        SynchronizationContext.Run(async () =>
        {
            var context = (SynchronizationContext)System.Threading.SynchronizationContext.Current!;
            using var network = new WebSocketServerNetwork(_source, context);
            using var socket = new PendingSocket();
            using var channel = new WebSocketServerNetworkChannel(_source, context, 1, socket,
                new IPEndPoint(IPAddress.Loopback, 1), network);
            var ws = Field<Session>(channel, "_session");
            var other = new Channel(_source);
            Session.Broadcast([ws, other.Connection], new Push());
            Session.Broadcast([ws, other.Connection], new Push());
            var first = other.Packets[0];
            var second = other.Packets[1];
            Assert.Same(first.GetBuffer(), socket.Pending.Array);
            Assert.Equal(2, first.References);
            Assert.Equal(2, second.References);
            channel.Dispose();
            Assert.Equal(2, first.References);
            Assert.Equal(1, second.References);
            first.Return();
            second.Return();
            Assert.True(first.IsRented);
            Assert.False(second.IsRented);
            socket.Complete.SetResult();
            await Task.Yield();
            Assert.False(first.IsRented);
        });
    }

    [Fact]
    public void ConcurrentReleasesKeepPublisherReferenceAlive()
    {
        var packet = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
        packet.WriteByte(42);
        Parallel.For(0, 4096, i =>
        {
            var reference = packet.Retain();
            if ((i & 1) == 0) reference.Return();
            else NetworkBufferPool.Return(reference);
        });
        Assert.Equal(1, packet.References);
        Assert.Equal(42, packet.SendBuffer[0]);
        packet.Return();
        Assert.False(packet.IsRented);
    }

    [Fact]
    public void SynchronousTcpSendFailureDoesNotReleaseOtherRecipientsPacket()
    {
        var context = new SynchronizationContext();
        Config.Session.IdleTimeout = 0;
        using var network = new TCPServerNetwork(_source, context, NetworkTarget.Outer);
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        using var channel = new TCPServerNetworkChannel(_source, socket, context, 1, NetworkTarget.Outer, network);
        var failed = Field<Session>(channel, "_session");
        var first = new Channel(_source);
        var last = new Channel(_source);
        var errors = new List<(Session Target, Exception Error)>();
        var push = new Push();
        socket.Dispose();

        var count = Session.Broadcast([first.Connection, failed, last.Connection], push,
            (target, error) => errors.Add((target, error)));

        Assert.Equal(2, count);
        var failure = Assert.Single(errors);
        Assert.Same(failed, failure.Target);
        Assert.IsType<ObjectDisposedException>(failure.Error);
        Assert.True(failed.IsDisposed);
        Assert.Equal((1, 1), (push.Writes, push.Disposals));
        var shared = Assert.Single(first.Packets);
        Assert.Same(shared, Assert.Single(last.Packets));
        Assert.Equal(2, shared.References);
        shared.Return();
        AssertOuter(shared, push.Body);
        shared.Return();
        Assert.False(shared.IsRented);
    }

    [Fact]
    public void ClosingTcpReleasesQueuedAndPendingReferences()
    {
        SynchronizationContext.Run(async () =>
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var context = (SynchronizationContext)System.Threading.SynchronizationContext.Current!;
            Config.Session.IdleTimeout = 0;
            using var network = new TCPServerNetwork(_source, context, NetworkTarget.Outer);
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var client = new TcpClient(AddressFamily.InterNetwork) { ReceiveBufferSize = 1024 };
            var connect = client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, timeout.Token);
            using var server = await listener.AcceptSocketAsync(timeout.Token);
            await connect;
            server.SendBufferSize = 1024;
            using var channel = new TCPServerNetworkChannel(_source, server, context, 1, NetworkTarget.Outer, network);
            var packet = NetworkBufferPool.Rent(NetworkStreamSource.Pack);
            packet.Write(new byte[512 * 1024], 0, 512 * 1024);
            for (var i = 0; i < 8; ++i)
            {
                channel.Send(packet.Retain());
            }
            channel.Dispose();
            while (packet.References > 1)
            {
                await Task.Delay(1, timeout.Token);
            }
            Assert.Equal(1, packet.References);
            channel.Send(packet.Retain());
            Assert.Equal(1, packet.References);
            packet.Return();
            Assert.False(packet.IsRented);
        });
    }

    [Fact]
    public void TcpLoopbackTransmitsOnlyTheGateSliceAndPreservesOrder()
    {
        SynchronizationContext.Run(async () =>
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var context = (SynchronizationContext)System.Threading.SynchronizationContext.Current!;
            var gate = CreateScene(2);
            var link = Connect(2);
            var a = Attach(gate, 1);
            var push = new Push { Body = Enumerable.Repeat((byte)0xAC, 256 * 1024).ToArray() };
            _source.RoamingScheduler.Broadcast([a.Terminus], push);
            var frame = Deliver(gate, Assert.Single(link.Packets), false);
            var expected = frame.SendBuffer.ToArray();
            AssertOuter(frame, push.Body);

            Config.Session.IdleTimeout = 0;
            using var network = new TCPServerNetwork(gate, context, NetworkTarget.Outer);
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var client = new TcpClient(AddressFamily.InterNetwork);
            var connect = client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, timeout.Token);
            using var server = await listener.AcceptSocketAsync(timeout.Token);
            await connect;
            server.SendBufferSize = 4096;
            using var channel = new TCPServerNetworkChannel(gate, server, context, 1, NetworkTarget.Outer, network);
            channel.Send(frame.Retain());
            channel.Send(frame.Retain());
            var received = new byte[expected.Length];
            for (var i = 0; i < 2; i++)
            {
                await client.GetStream().ReadExactlyAsync(received, timeout.Token);
                Assert.True(expected.AsSpan().SequenceEqual(received));
            }
            while (frame.References > 1)
            {
                await Task.Delay(1, timeout.Token);
            }
            Assert.Equal(1, frame.References);
            AssertOuter(frame, push.Body);
            frame.Return();
            Assert.False(frame.IsRented);
        });
    }

    private sealed class PendingSocket : WebSocket
    {
        public readonly TaskCompletionSource Complete = new();
        public ArraySegment<byte> Pending;
        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType type, bool end, CancellationToken token)
        {
            Pending = buffer;
            return Complete.Task;
        }
        public override WebSocketState State => WebSocketState.Open;
        public override WebSocketCloseStatus? CloseStatus => null;
        public override string CloseStatusDescription => null;
        public override string SubProtocol => null;
        public override void Abort() { }
        public override void Dispose() { }
        public override Task CloseAsync(WebSocketCloseStatus code, string text, CancellationToken token) => Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus code, string text, CancellationToken token) => Task.CompletedTask;
        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken token) =>
            throw new NotSupportedException();
    }
}
