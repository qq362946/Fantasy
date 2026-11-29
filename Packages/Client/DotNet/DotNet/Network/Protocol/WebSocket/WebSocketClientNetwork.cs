using System.Buffers;
using System.Net.WebSockets;
using Fantasy.Exceptions;
using Fantasy.Stream;
using Fantasy.Tasks;
// ReSharper disable CheckNamespace

namespace Fantasy.Network;

/// <summary>
/// WebSocket 客户端网络。连接建立后的所有状态都只在 Session 线程上读写（await 之后会回到 Session 的同步上下文）。
/// 包格式和 TCP 外网完全一样；WebSocket 被当成字节流使用，一个包发成一条二进制消息。
/// 心跳和超时检测由 Session 负责，所以不开 WebSocket 自己的 Ping。
/// </summary>
internal sealed class WebSocketClientNetwork(Session session, SynchronizationContext context) : INetwork
{
    private const int ReceiveBufferSize = 8192;
    /// <summary>
    /// 断开时发送关闭帧的最长等待时间，超时就直接中断连接。
    /// </summary>
    private const int CloseTimeout = 500;

    private bool _isInit;
    private bool _isConnected;
    private bool _isSending;

    private ClientWebSocket _webSocket;
    private OuterPacketParser _parser;

    // Connect 的等待方；连接成功、失败或释放时完成一次。
    private FTask<bool> _connectTask;
    private Exception _connectError;

    private readonly Queue<NetworkPackStream> _sendQueue = new Queue<NetworkPackStream>();

    private bool IsDisposed { get; set; }

    #region Connect

    /// <summary>
    /// 连接服务器。remoteAddress 可以是 "127.0.0.1:20000"、"[::1]:20000"、"game.example.com:20000"（都按 ws:// 连接），
    /// 也可以是完整地址，比如 "wss://game.example.com/ws"（经过 Nginx 等反向代理做 TLS 时使用）。
    /// </summary>
    public async FTask<bool> Connect(string remoteAddress, int connectTimeout)
    {
        if (_isInit)
        {
            throw new NotSupportedException("WebSocketClientNetwork Has already been Connected. If you want to call Connect again, please re instantiate it.");
        }

        _isInit = true;

        var uri = GetWebSocketUri(remoteAddress);
        var connectTask = FTask<bool>.Create();
        _connectTask = connectTask;

        // 之后的所有状态都只在 Session 线程上读写。
        context.Post(() => _ = ConnectAsync(uri, connectTimeout));

        if (await connectTask)
        {
            return true;
        }

        throw _connectError ?? new ObjectDisposedException(nameof(WebSocketClientNetwork));
    }

    private async Task ConnectAsync(Uri uri, int connectTimeout)
    {
        if (IsDisposed)
        {
            return;
        }

        var webSocket = new ClientWebSocket();
        _webSocket = webSocket;
        _parser = new OuterPacketParser(session);

        using var timeout = new CancellationTokenSource(connectTimeout);

        try
        {
            webSocket.Options.KeepAliveInterval = TimeSpan.Zero;
            await webSocket.ConnectAsync(uri, timeout.Token);
        }
        catch (Exception e)
        {
            // 连接中被 Dispose：Dispose 已经让 Connect 的等待方失败了。
            if (IsDisposed)
            {
                return;
            }

            if (timeout.IsCancellationRequested)
            {
                _connectError = new TimeoutException($"连接超时：{uri}，等待 {connectTimeout}ms");
            }
            else
            {
                // WebSocketException 的 Message 只有笼统的 "Unable to connect to the remote server"，真正的原因在最内层的异常里。
                var cause = e.GetBaseException();
                Log.Error($"连接失败：{uri}，错误：{cause.GetType().Name}: {cause.Message}");
                _connectError = e;
            }

            Dispose(SessionDisconnectReason.NetworkError);
            return;
        }

        if (IsDisposed)
        {
            return;
        }

        _isConnected = true;
        _ = ReceiveAsync(webSocket);

        var connectTask = _connectTask;
        _connectTask = null;
        connectTask?.SetResult(true);
    }

    /// <summary>
    /// 把 "host:port" 转成 ws:// 地址；已经是 ws:// 或 wss:// 的地址原样使用。
    /// </summary>
    internal static Uri GetWebSocketUri(string remoteAddress)
    {
        if (string.IsNullOrEmpty(remoteAddress))
        {
            throw new FormatException("Address cannot be null or empty");
        }

        if (remoteAddress.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) ||
            remoteAddress.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
        {
            return new Uri(remoteAddress);
        }

        var portSeparator = remoteAddress.LastIndexOf(':');

        if (portSeparator <= 0 || !ushort.TryParse(remoteAddress.AsSpan(portSeparator + 1), out var port))
        {
            throw new FormatException($"Invalid address '{remoteAddress}', expected host:port");
        }

        var host = remoteAddress[..portSeparator];

        // 不带方括号的 IPv6 地址需要加上方括号。
        if (host.Contains(':') && host[0] != '[')
        {
            host = $"[{host}]";
        }

        return new Uri($"ws://{host}:{port}/");
    }

    #endregion

    public void Dispose()
    {
        Dispose(SessionDisconnectReason.Local);
    }

    private void Dispose(SessionDisconnectReason reason)
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;

        try
        {
            _parser?.Dispose();
            _parser = null;

            // 正在发送的那一个由发送循环自己归还。
            while (_sendQueue.TryDequeue(out var packStream))
            {
                packStream.Return();
            }

            // 关闭 WebSocket 会让挂起的连接、接收和发送结束，它们发现 IsDisposed 后自己退出。
            if (_webSocket != null)
            {
                _ = CloseAsync(_webSocket);
                _webSocket = null;
            }
        }
        catch (Exception e)
        {
            Log.Error(e);
        }
        finally
        {
            var connectTask = _connectTask;
            _connectTask = null;

            try
            {
                // 还在连接中：让 Connect 的等待方以失败结束。
                connectTask?.SetResult(false);
            }
            finally
            {
                session.Dispose(reason);
            }
        }
    }

    /// <summary>
    /// 先尽量发一个关闭帧，让服务器收到正常关闭，然后释放连接。
    /// Session 释放后它的线程可能已经停了，所以这里不回到 Session 线程（ConfigureAwait(false)）。
    /// </summary>
    private static async Task CloseAsync(ClientWebSocket webSocket)
    {
        try
        {
            if (webSocket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var timeout = new CancellationTokenSource(CloseTimeout);
                await webSocket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token).ConfigureAwait(false);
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

    private async Task ReceiveAsync(ClientWebSocket webSocket)
    {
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

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    Dispose(SessionDisconnectReason.RemoteClosed);
                    return;
                }

                // 只接受二进制消息。
                if (result.MessageType != WebSocketMessageType.Binary)
                {
                    Dispose(SessionDisconnectReason.ProtocolError);
                    return;
                }

                Memory<byte> receiveBuffer = buffer.AsMemory(0, result.Count);

                // 业务处理里可能释放 Session，所以每个包之后都要检查。
                while (!IsDisposed && _parser.Parse(ref receiveBuffer, out var packStream))
                {
                    session.OnReceive(packStream);
                }
            }
        }
        catch (PacketParserException e)
        {
            Log.Warning($"{e}");
            Dispose(SessionDisconnectReason.ProtocolError);
        }
        catch (Exception e)
        {
            if (IsDisconnectException(e))
            {
                Dispose(SessionDisconnectReason.NetworkError);
                return;
            }

            if (!IsDisposed)
            {
                Log.Warning($"{e}");
            }

            Dispose(SessionDisconnectReason.ProtocolError);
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
        // Session 在连接成功后才交给使用者，正常不会在连接完成前发送。
        if (IsDisposed || !_isConnected)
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

    public void Send<T>(uint rpcId, T message) where T : IMessage
    {
        if (IsDisposed || !_isConnected)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }

        Send(_parser.Pack(ref rpcId, typeof(T), message));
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
                Log.Error(e);
            }

            Dispose(SessionDisconnectReason.NetworkError);
        }
        finally
        {
            _isSending = false;
        }
    }

    #endregion
}
