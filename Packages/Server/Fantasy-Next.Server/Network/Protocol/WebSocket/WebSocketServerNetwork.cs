using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using Fantasy.Helper;
using Fantasy.Network.Message;
using NetWebSocket = System.Net.WebSockets.WebSocket;
// ReSharper disable CheckNamespace

namespace Fantasy.Network.WebSocket;

/// <summary>
/// WebSocket 服务器网络，只用于外网（客户端和服务器之间）。
/// 直接用 TCP Socket 监听，自己完成 HTTP 升级握手，再交给 System.Net.WebSockets 处理帧。
/// 所有方法都在 Scene 线程上执行：异步方法从 Scene 线程启动，await 之后会回到 Scene 的同步上下文。
/// </summary>
internal sealed class WebSocketServerNetwork : IServerNetwork
{
    /// <summary>
    /// 握手必须在这个时间内完成，避免连上来不发数据的连接一直占着 Socket。
    /// </summary>
    private const int HandshakeTimeout = 5000;
    /// <summary>
    /// 握手请求（请求行 + 全部请求头）的最大字节数。
    /// </summary>
    private const int MaxHandshakeSize = 8192;
    private const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
    private static readonly byte[] BadRequestResponse = "HTTP/1.1 400 Bad Request\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"u8.ToArray();

    private Socket _socket;
    private long _idleTimerId;

    private readonly Random _random = new Random();
    private readonly Dictionary<uint, WebSocketServerNetworkChannel> _connectionChannel = new Dictionary<uint, WebSocketServerNetworkChannel>();
    private readonly List<WebSocketServerNetworkChannel> _idleChannels = new List<WebSocketServerNetworkChannel>();

    public Scene Scene { get; private set; }
    public bool IsDisposed { get; private set; }
    public NetworkTarget NetworkTarget { get; private set; }
    public INetworkMessageScheduler MessageScheduler { get; private set; }
    public SynchronizationContext Context { get; private set; }

    private uint ChannelId
    {
        get
        {
            uint channelId;
            do
            {
                channelId = 0xC0000000 | (uint)_random.Next();
            } while (_connectionChannel.ContainsKey(channelId));

            return channelId;
        }
    }

    internal WebSocketServerNetwork(Scene scene, SynchronizationContext context)
    {
        Scene = scene;
        Context = context;
        NetworkTarget = NetworkTarget.Outer;
        MessageScheduler = new OuterMessageScheduler(Scene.MessageDispatcher);
    }

    public void Listen(string address)
    {
        var socketBindAddress = IPEndPointHelper.Parse(address, true);

        _socket = new Socket(socketBindAddress.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        _socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, false);

        if (socketBindAddress.AddressFamily == AddressFamily.InterNetworkV6)
        {
            _socket.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.IPv6Only, false);
        }

        _socket.Bind(socketBindAddress);
        _socket.Listen(int.MaxValue);
        _socket.SetSocketBufferToOsLimit();

        // 计时器和 await 的续体都要在 Scene 线程上，所以投递过去再开始。
        Context.Post(Start);
    }

    private void Start()
    {
        if (IsDisposed)
        {
            return;
        }

        // 任意一项小于等于 0 表示不检测。
        if (Config.Session.IdleTimeout > 0 && Config.Session.IdleInterval > 0)
        {
            _idleTimerId = Scene.TimerScheduler.RepeatedTimer(Config.Session.IdleInterval, CheckIdle);
        }

        _ = AcceptLoopAsync();
    }

    public void RemoveChannel(uint channelId)
    {
        _connectionChannel.Remove(channelId);
    }

    /// <summary>
    /// 断开超过 IdleTimeout 没有收到任何数据（包括心跳）的连接。
    /// </summary>
    private void CheckIdle()
    {
        var deadline = TimeHelper.Now - Config.Session.IdleTimeout;

        foreach (var channel in _connectionChannel.Values)
        {
            if (channel.LastReceiveTime < deadline)
            {
                _idleChannels.Add(channel);
            }
        }

        // Dispose 会把通道从 _connectionChannel 里移除，所以不能在上面的遍历里直接调用。
        foreach (var channel in _idleChannels)
        {
            channel.Dispose();
        }

        _idleChannels.Clear();
    }

    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;

        if (_idleTimerId != 0)
        {
            Scene.TimerScheduler.Remove(ref _idleTimerId);
        }

        foreach (var channel in _connectionChannel.Values.ToArray())
        {
            channel.Dispose();
        }

        _connectionChannel.Clear();

        // 关闭监听 Socket 会结束挂起的 Accept；还在握手中的连接会在握手结束后看到 IsDisposed 自己关闭。
        _socket?.Dispose();
        _socket = null;

        Scene = null;
        Context = null;
        MessageScheduler = null;
        NetworkTarget = NetworkTarget.None;
    }

    #region Accept

    private async Task AcceptLoopAsync()
    {
        var listenSocket = _socket;

        while (!IsDisposed)
        {
            Socket socket;

            try
            {
                socket = await listenSocket.AcceptAsync();
            }
            catch (Exception e)
            {
                if (IsDisposed)
                {
                    return;
                }

                // Accept 出错（例如对端在 Accept 前就重置了连接）不能让监听停下来。
                // 不原地重试，而是排到队列后面再试，让 Scene 线程先处理其他工作。
                Log.Error($"WebSocket Accept Error: {e.Message}");
                await Task.Yield();
                continue;
            }

            if (IsDisposed)
            {
                socket.Dispose();
                return;
            }

            // 每个连接单独握手，慢的客户端不会挡住后面的连接。
            _ = AcceptChannelAsync(socket);
        }
    }

    private async Task AcceptChannelAsync(Socket socket)
    {
        WebSocketServerNetworkChannel channel = null;

        try
        {
            socket.NoDelay = true;
            var remoteEndPoint = await HandshakeAsync(socket);

            if (remoteEndPoint == null || IsDisposed)
            {
                return;
            }

            // 空闲检测由 Session 的心跳负责（和 TCP、KCP 一致），所以不开 WebSocket 自己的 Ping。
            var webSocket = NetWebSocket.CreateFromStream(new NetworkStream(socket, ownsSocket: true), new WebSocketCreationOptions
            {
                IsServer = true,
                KeepAliveInterval = TimeSpan.Zero
            });

            var channelId = ChannelId;
            channel = new WebSocketServerNetworkChannel(Scene, Context, channelId, webSocket, remoteEndPoint, this);
            _connectionChannel.Add(channelId, channel);
            channel.StartReceive();
        }
        catch (Exception e)
        {
            // 握手超时、对端断开都是常见情况，不记日志。
            if (!IsDisposed && e is not (OperationCanceledException or SocketException or ObjectDisposedException))
            {
                Log.Error(e);
            }

            channel?.Dispose();
        }
        finally
        {
            if (channel == null)
            {
                socket.Dispose();
            }
        }
    }

    /// <summary>
    /// 完成 WebSocket 的 HTTP 升级握手。
    /// 成功时返回客户端地址，失败时返回 null，调用方负责关闭 Socket。
    /// </summary>
    private static async Task<IPEndPoint> HandshakeAsync(Socket socket)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(MaxHandshakeSize);

        try
        {
            using var timeout = new CancellationTokenSource(HandshakeTimeout);
            var length = 0;
            int headerEnd;

            while ((headerEnd = buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8)) < 0)
            {
                if (length == MaxHandshakeSize)
                {
                    return null;
                }

                var read = await socket.ReceiveAsync(buffer.AsMemory(length, MaxHandshakeSize - length), SocketFlags.None, timeout.Token);

                if (read == 0)
                {
                    return null;
                }

                length += read;
            }

            // 客户端必须等到 101 响应后才能发帧，所以请求头后面不应该还有数据。
            if (headerEnd + 4 != length ||
                !TryParseHandshake(Encoding.ASCII.GetString(buffer, 0, headerEnd), (IPEndPoint)socket.RemoteEndPoint, out var accept, out var remoteEndPoint))
            {
                await socket.SendAsync(BadRequestResponse, SocketFlags.None, timeout.Token);
                return null;
            }

            var response = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n");
            await socket.SendAsync(response, SocketFlags.None, timeout.Token);
            return remoteEndPoint;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// 校验握手请求，算出 Sec-WebSocket-Accept，并取得客户端的真实地址。
    /// </summary>
    internal static bool TryParseHandshake(string request, IPEndPoint socketEndPoint, out string accept, out IPEndPoint remoteEndPoint)
    {
        accept = null;
        remoteEndPoint = null;

        ReadOnlySpan<char> upgrade = default, connection = default, version = default, key = default;
        ReadOnlySpan<char> realIp = default, forwardedFor = default, cfIp = default;
        var isRequestLine = true;

        // 逐行切片解析，只记下握手需要的请求头，不为任何请求头分配字符串。
        foreach (var line in request.AsSpan().EnumerateLines())
        {
            if (isRequestLine)
            {
                if (!line.StartsWith("GET ", StringComparison.Ordinal))
                {
                    return false;
                }

                isRequestLine = false;
                continue;
            }

            var colon = line.IndexOf(':');

            if (colon <= 0)
            {
                return false;
            }

            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();

            // 请求头名字不区分大小写，经过 HTTP/2 代理后通常是全小写。
            if (name.Equals("Upgrade", StringComparison.OrdinalIgnoreCase)) upgrade = value;
            else if (name.Equals("Connection", StringComparison.OrdinalIgnoreCase)) connection = value;
            else if (name.Equals("Sec-WebSocket-Version", StringComparison.OrdinalIgnoreCase)) version = value;
            else if (name.Equals("Sec-WebSocket-Key", StringComparison.OrdinalIgnoreCase)) key = value;
            else if (name.Equals("X-Real-IP", StringComparison.OrdinalIgnoreCase)) realIp = value;
            else if (name.Equals("X-Forwarded-For", StringComparison.OrdinalIgnoreCase)) forwardedFor = value;
            else if (name.Equals("CF-Connecting-IP", StringComparison.OrdinalIgnoreCase)) cfIp = value;
        }

        // Key 必须是 16 字节的 Base64，也就是 24 个字符。
        // Connection 可能是 "keep-alive, Upgrade"（Firefox），所以用包含判断。
        if (!upgrade.Contains("websocket", StringComparison.OrdinalIgnoreCase) ||
            !connection.Contains("upgrade", StringComparison.OrdinalIgnoreCase) ||
            version is not "13" ||
            key.Length != 24 ||
            !Convert.TryFromBase64Chars(key, stackalloc byte[16], out var keyLength) || keyLength != 16)
        {
            return false;
        }

        // Sec-WebSocket-Accept = Base64(SHA1(Key + GUID))，全部在栈上算，只分配最后的结果字符串。
        Span<byte> keyAndGuid = stackalloc byte[24 + WebSocketGuid.Length];
        Encoding.ASCII.GetBytes(key, keyAndGuid);
        Encoding.ASCII.GetBytes(WebSocketGuid, keyAndGuid[24..]);
        Span<byte> hash = stackalloc byte[SHA1.HashSizeInBytes];
        SHA1.HashData(keyAndGuid, hash);
        accept = Convert.ToBase64String(hash);

        remoteEndPoint = new IPEndPoint(GetRealClientAddress(realIp, forwardedFor, cfIp) ?? socketEndPoint.Address, socketEndPoint.Port);
        return true;
    }

    /// <summary>
    /// 从反向代理（Nginx、Cloudflare）加的请求头里取客户端真实 IP。
    /// 优先级: X-Real-IP > X-Forwarded-For 的第一个地址 > CF-Connecting-IP。
    /// 这些头客户端自己也能伪造；没有代理直接对外时，RemoteEndPoint 不可信，需要时改成只信任配置里的代理地址。
    /// </summary>
    private static IPAddress GetRealClientAddress(ReadOnlySpan<char> realIp, ReadOnlySpan<char> forwardedFor, ReadOnlySpan<char> cfIp)
    {
        if (IPAddress.TryParse(realIp, out var address))
        {
            return address;
        }

        var comma = forwardedFor.IndexOf(',');

        if (IPAddress.TryParse((comma >= 0 ? forwardedFor[..comma] : forwardedFor).Trim(), out address))
        {
            return address;
        }

        return IPAddress.TryParse(cfIp, out address) ? address : null;
    }

    #endregion
}
