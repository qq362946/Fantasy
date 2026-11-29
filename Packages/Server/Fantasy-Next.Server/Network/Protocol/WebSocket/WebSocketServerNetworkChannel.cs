using System.Buffers;
using System.Net;
using System.Net.WebSockets;
using Fantasy.Exceptions;
using Fantasy.Network.Message;
using Fantasy.Stream;
using NetWebSocket = System.Net.WebSockets.WebSocket;
// ReSharper disable CheckNamespace

namespace Fantasy.Network.WebSocket;

/// <summary>
/// WebSocket 服务器网络通道。所有方法都在 Scene 线程上执行（await 之后会回到 Scene 的同步上下文）。
/// 包格式和 TCP 外网完全一样；WebSocket 被当成字节流使用，消息边界不重要：
/// 客户端可以一条 WebSocket 消息一个包，也可以把多个包合在一条消息里，或者一个包拆成多条消息。
/// </summary>
internal sealed class WebSocketServerNetworkChannel : INetworkChannel
{
    private const int ReceiveBufferSize = 8192;
    /// <summary>
    /// 断开时发送关闭帧的最长等待时间，超时就直接中断连接。
    /// </summary>
    private const int CloseTimeout = 2000;

    private bool _isSending;
    private Session _session;
    private NetWebSocket _webSocket;
    private IMessageParser _parser;
    private readonly Queue<NetworkPackStream> _sendQueue = new Queue<NetworkPackStream>();

    public Scene Scene { get; private set; }
    public bool IsDisposed { get; private set; }
    public uint ChannelId { get; private set; }
    public NetworkTarget NetworkTarget { get; private set; }
    public IServerNetwork Network { get; private set; }
    public EndPoint RemoteEndPoint { get; private set; }
    public long LastReceiveTime => _session?.LastReceiveTime ?? 0;
    public SynchronizationContext Context { get; private set; }

    public WebSocketServerNetworkChannel(Scene scene, SynchronizationContext context, uint channelId, NetWebSocket webSocket, IPEndPoint remoteEndPoint, IServerNetwork network)
    {
        Scene = scene;
        Context = context;
        ChannelId = channelId;
        NetworkTarget = NetworkTarget.Outer;
        RemoteEndPoint = remoteEndPoint;
        Network = network;
        _webSocket = webSocket;
        _parser = new OuterPacketParser(scene);
        _session = new Session(this, network.MessageScheduler, NetworkTarget.Outer);
    }

    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;

        try
        {
            Network.RemoveChannel(ChannelId);

            _parser.Dispose();
            _parser = null;

            // 正在发送的那一个由发送循环自己归还。
            while (_sendQueue.TryDequeue(out var packStream))
            {
                packStream.Return();
            }

            // 关闭 WebSocket 会让挂起的接收和发送结束，它们发现 IsDisposed 后自己退出。
            _ = CloseAsync(_webSocket);
            _webSocket = null;
        }
        finally
        {
            ChannelId = 0;
            Scene = null;
            Network = null;
            Context = null;
            RemoteEndPoint = null;
            _session.Dispose();
            _session = null;
        }
    }

    /// <summary>
    /// 先尽量发一个关闭帧，让客户端收到正常关闭（1000）而不是异常断开（1006），然后释放连接。
    /// </summary>
    private static async Task CloseAsync(NetWebSocket webSocket)
    {
        try
        {
            if (webSocket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var timeout = new CancellationTokenSource(CloseTimeout);
                await webSocket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
            }
        }
        catch
        {
            // 关闭过程中的异常可以忽略，下面的 Dispose 会中断连接。
        }
        finally
        {
            webSocket.Dispose();
        }
    }

    /// <summary>
    /// 网络断开、对端关闭这类异常是正常情况，不记日志。
    /// </summary>
    private static bool IsDisconnectException(Exception e)
    {
        return e is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException;
    }

    #region Receive

    public void StartReceive()
    {
        _ = ReceiveAsync();
    }

    private async Task ReceiveAsync()
    {
        var webSocket = _webSocket;
        // 缓冲区由接收循环持有，循环结束时才归还，避免 Dispose 时接收还在使用它。
        var buffer = ArrayPool<byte>.Shared.Rent(ReceiveBufferSize);

        try
        {
            while (!IsDisposed)
            {
                var result = await webSocket.ReceiveAsync(buffer.AsMemory(), CancellationToken.None);

                if (IsDisposed)
                {
                    return;
                }

                // 只接受二进制消息；收到关闭帧或文本消息都断开连接。
                if (result.MessageType != WebSocketMessageType.Binary)
                {
                    Dispose();
                    return;
                }

                if (result.Count == 0)
                {
                    continue;
                }

                // 这一次读取里可能有很多个包，接收时间只记一次。
                _session.MarkReceived();
                Memory<byte> receiveBuffer = buffer.AsMemory(0, result.Count);

                // 业务处理里可能释放通道，所以每个包之后都要检查。
                while (!IsDisposed && _parser.Parse(ref receiveBuffer, out var packStream))
                {
                    _session.OnReceive(packStream);
                }
            }
        }
        catch (PacketParserException e)
        {
            Log.Warning($"RemoteAddress:{RemoteEndPoint} \n{e}");
            Dispose();
        }
        catch (Exception e)
        {
            if (!IsDisposed && !IsDisconnectException(e))
            {
                Log.Error($"RemoteAddress:{RemoteEndPoint} \n{e}");
            }

            Dispose();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    #endregion

    #region Send

    public void Send(NetworkPackStream packStream)
    {
        if (IsDisposed)
        {
            packStream.Return();
            return;
        }

        _sendQueue.Enqueue(packStream);

        if (!_isSending)
        {
            _ = SendAsync();
        }
    }

    public void Send<T>(T message, UInt128 peerId, uint rpcId) where T : IMessage
    {
        Send(message, typeof(T), peerId, rpcId);
    }

    public void Send(IMessage message, Type messageType, UInt128 peerId, uint rpcId = 0)
    {
        if (IsDisposed)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }

        Send(_parser.Pack(ref rpcId, ref peerId, messageType, message));
    }

    /// <summary>
    /// 发送循环：同一时间只有一个，按顺序把队列里的包逐个发出去，队列空了就退出。
    /// </summary>
    private async Task SendAsync()
    {
        _isSending = true;
        var webSocket = _webSocket;

        try
        {
            while (!IsDisposed && _sendQueue.TryDequeue(out var packStream))
            {
                try
                {
                    await webSocket.SendAsync(
                        packStream.GetBuffer().AsMemory(0, (int)packStream.Position),
                        WebSocketMessageType.Binary,
                        true,
                        CancellationToken.None);
                }
                finally
                {
                    packStream.Return();
                }
            }
        }
        catch (Exception e)
        {
            if (!IsDisposed && !IsDisconnectException(e))
            {
                Log.Error($"RemoteAddress:{RemoteEndPoint} \n{e}");
            }

            Dispose();
        }
        finally
        {
            _isSending = false;
        }
    }

    #endregion
}
