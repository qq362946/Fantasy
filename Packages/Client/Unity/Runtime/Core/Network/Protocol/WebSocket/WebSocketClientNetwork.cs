using System;
using System.Buffers;
using System.Collections.Generic;
using Fantasy.Exceptions;
using Fantasy.Stream;
using Fantasy.Tasks;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#else
using System.IO;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
// ReSharper disable AssignNullToNotNullAttribute
#endif
// ReSharper disable CheckNamespace

namespace Fantasy.Network
{
    /// <summary>
    /// WebSocket 客户端网络。所有状态都只在主线程上读写。
    /// 包格式和 TCP 外网完全一样；WebSocket 被当成字节流使用，一个包发成一条二进制消息。
    /// 心跳和超时检测由 Session 负责，所以不开 WebSocket 自己的 Ping。
    /// 传输层分两种：WebGL 里用浏览器的 WebSocket（见 WebSocketWebGL.cs 和 Plugins/WebGL/FantasyWebSocket.jslib），
    /// 其他平台（包括编辑器）用 ClientWebSocket。两种只在 #if 的部分不同。
    /// </summary>
    internal sealed class WebSocketClientNetwork : INetwork
    {
        private readonly Session _session;
        private readonly SynchronizationContext _context;

        private bool _isInit;
        private bool _isConnected;
        private OuterPacketParser _parser;

        // Connect 的等待方；连接成功、失败或释放时完成一次。
        private FTask<bool> _connectTask;
        private Exception _connectError;

        private bool IsDisposed { get; set; }

        public WebSocketClientNetwork(Session session, SynchronizationContext context)
        {
            _session = session;
            _context = context;
        }

        #region Connect

        /// <summary>
        /// 连接服务器。remoteAddress 可以是 "127.0.0.1:20000"、"[::1]:20000"、"game.example.com:20000"（都按 ws:// 连接），
        /// 也可以是完整地址，比如 "wss://game.example.com/ws"（经过 Nginx 等反向代理做 TLS 时使用；https 页面里的 WebGL 必须用 wss://）。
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

            _context.Post(() => StartConnect(uri, connectTimeout));

            if (await connectTask)
            {
                return true;
            }

            throw _connectError ?? new ObjectDisposedException(nameof(WebSocketClientNetwork));
        }

        private void OnConnected()
        {
            _isConnected = true;

            var connectTask = _connectTask;
            _connectTask = null;
            connectTask?.SetResult(true);
        }

        private void OnConnectFailed(Exception error)
        {
            // 连接中被 Dispose：Dispose 已经让 Connect 的等待方失败了。
            if (IsDisposed)
            {
                return;
            }

            _connectError = error;
            Dispose(SessionDisconnectReason.NetworkError);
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

            var host = remoteAddress.Substring(0, portSeparator);

            // 不带方括号的 IPv6 地址需要加上方括号。
            if (host.IndexOf(':') >= 0 && host[0] != '[')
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
                CloseTransport();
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
                    _session.Dispose(reason);
                }
            }
        }

        #region Receive

        /// <summary>
        /// 解析收到的一段数据并交给 Session。返回 false 表示连接已经释放，调用方不要再继续接收。
        /// </summary>
        private bool OnReceive(Memory<byte> receiveBuffer)
        {
            try
            {
                // 业务处理里可能释放 Session，所以每个包之后都要检查。
                while (!IsDisposed && _parser.Parse(ref receiveBuffer, out var packStream))
                {
                    _session.OnReceive(packStream);
                }
            }
            catch (PacketParserException e)
            {
                Log.Warning($"{e}");
                Dispose(SessionDisconnectReason.ProtocolError);
            }
            catch (Exception e)
            {
                if (!IsDisposed)
                {
                    Log.Warning($"{e}");
                }

                Dispose(SessionDisconnectReason.ProtocolError);
            }

            return !IsDisposed;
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

            SendPackStream(packStream);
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

            SendPackStream(_parser.Pack(ref rpcId, typeof(T), message));
        }

        #endregion

#if UNITY_WEBGL && !UNITY_EDITOR
        #region WebGL 传输层（浏览器 WebSocket，回调都在主线程上）

        private int _socketId;
        private long _connectTimeoutId;

        private void StartConnect(Uri uri, int connectTimeout)
        {
            if (IsDisposed)
            {
                return;
            }

            _parser = new TCPOuterPacketParser(_session);
            _socketId = WebSocketWebGL.Connect(uri.ToString(), this);

            if (_socketId <= 0)
            {
                _socketId = 0;
                OnConnectFailed(new Exception($"连接失败：{uri}，浏览器拒绝创建 WebSocket（地址无效，或者在 https 页面里使用了 ws://）"));
                return;
            }

            // 浏览器的 WebSocket 没有连接超时，自己计时。
            _connectTimeoutId = Client.TimerScheduler.OnceTimer(connectTimeout, () =>
            {
                _connectTimeoutId = 0;
                OnConnectFailed(new TimeoutException($"连接超时：{uri}，等待 {connectTimeout}ms"));
            });
        }

        private void CloseTransport()
        {
            RemoveConnectTimeout();

            if (_socketId != 0)
            {
                WebSocketWebGL.Close(_socketId);
                _socketId = 0;
            }
        }

        private void RemoveConnectTimeout()
        {
            if (_connectTimeoutId == 0)
            {
                return;
            }

            Client.TimerScheduler?.Remove(_connectTimeoutId);
            _connectTimeoutId = 0;
        }

        private void SendPackStream(NetworkPackStream packStream)
        {
            // 浏览器已经关闭了连接，关闭的处理还在队列里等着执行：直接丢弃，断开原因交给它。
            if (_socketId == 0)
            {
                packStream.Return();
                return;
            }

            bool sent;

            try
            {
                // 浏览器在 send 时就把数据复制走了，所以发完可以马上归还。
                sent = WebSocketWebGL.Send(_socketId, packStream.GetBuffer(), (int)packStream.Position);
            }
            finally
            {
                packStream.Return();
            }

            if (!sent)
            {
                Dispose(SessionDisconnectReason.NetworkError);
            }
        }

        // 浏览器的事件在 Unity 帧循环之外触发。和 TCP、KCP 一样，三个回调都只把事件投递到 context，
        // 由 FantasyRuntime.Update 处理，这样消息处理器、await 之后的代码总在 Update 里执行。
        // 投递是先进先出的，打开、消息、关闭的顺序不会乱。

        internal void OnWebGLOpen()
        {
            _context.Post(() =>
            {
                if (IsDisposed)
                {
                    return;
                }

                RemoveConnectTimeout();
                OnConnected();
            });
        }

        /// <summary>
        /// length 为 -1 表示收到的是文本消息。data 指向的内存只在这次调用里有效，所以先复制出来。
        /// </summary>
        internal void OnWebGLMessage(IntPtr data, int length)
        {
            if (length == 0)
            {
                return;
            }

            byte[] buffer = null;

            if (length > 0)
            {
                buffer = ArrayPool<byte>.Shared.Rent(length);
                Marshal.Copy(data, buffer, 0, length);
            }

            _context.Post(() =>
            {
                if (buffer == null)
                {
                    // 只接受二进制消息。
                    if (!IsDisposed)
                    {
                        Dispose(SessionDisconnectReason.ProtocolError);
                    }

                    return;
                }

                try
                {
                    if (!IsDisposed)
                    {
                        OnReceive(buffer.AsMemory(0, length));
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            });
        }

        internal void OnWebGLClose(int code)
        {
            // 连接在浏览器里已经没了，马上标记，之后的发送直接丢弃。
            _socketId = 0;

            _context.Post(() =>
            {
                if (IsDisposed)
                {
                    return;
                }

                if (!_isConnected)
                {
                    OnConnectFailed(new Exception($"连接失败，WebSocket 关闭码：{code}"));
                    return;
                }

                // 1000 是服务器正常关闭；1006 等是网络断开。
                Dispose(code == 1000 ? SessionDisconnectReason.RemoteClosed : SessionDisconnectReason.NetworkError);
            });
        }

        #endregion
#else
        #region ClientWebSocket 传输层（await 之后回到主线程的 Fantasy 同步上下文）

        private const int ReceiveBufferSize = 8192;
        /// <summary>
        /// 断开时发送关闭帧的最长等待时间，超时就直接中断连接。
        /// </summary>
        private const int CloseTimeout = 500;

        private bool _isSending;
        private ClientWebSocket _webSocket;
        private readonly Queue<NetworkPackStream> _sendQueue = new Queue<NetworkPackStream>();

        private void StartConnect(Uri uri, int connectTimeout)
        {
            _ = ConnectAsync(uri, connectTimeout);
        }

        private async Task ConnectAsync(Uri uri, int connectTimeout)
        {
            if (IsDisposed)
            {
                return;
            }

            var webSocket = new ClientWebSocket();
            _webSocket = webSocket;
            _parser = new OuterPacketParser(_session);

            using var timeout = new CancellationTokenSource(connectTimeout);

            try
            {
                webSocket.Options.KeepAliveInterval = TimeSpan.Zero;
                await webSocket.ConnectAsync(uri, timeout.Token);
            }
            catch (Exception e)
            {
                if (IsDisposed)
                {
                    return;
                }

                if (timeout.IsCancellationRequested)
                {
                    OnConnectFailed(new TimeoutException($"连接超时：{uri}，等待 {connectTimeout}ms"));
                    return;
                }

                // WebSocketException 的 Message 只有笼统的 "Unable to connect to the remote server"，真正的原因在最内层的异常里。
                var cause = e.GetBaseException();
                Log.Error($"连接失败：{uri}，错误：{cause.GetType().Name}: {cause.Message}");
                OnConnectFailed(e);
                return;
            }

            if (IsDisposed)
            {
                return;
            }

            _ = ReceiveAsync(webSocket);
            OnConnected();
        }

        private void CloseTransport()
        {
            // 正在发送的那一个由发送循环自己归还。
            while (_sendQueue.Count > 0)
            {
                _sendQueue.Dequeue().Return();
            }

            // 关闭 WebSocket 会让挂起的连接、接收和发送结束，它们发现 IsDisposed 后自己退出。
            if (_webSocket != null)
            {
                _ = CloseAsync(_webSocket);
                _webSocket = null;
            }
        }

        /// <summary>
        /// 先尽量发一个关闭帧，让服务器收到正常关闭，然后释放连接。
        /// </summary>
        private static async Task CloseAsync(ClientWebSocket webSocket)
        {
            try
            {
                if (webSocket.State == WebSocketState.Open || webSocket.State == WebSocketState.CloseReceived)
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
            return e is WebSocketException || e is IOException || e is OperationCanceledException || e is ObjectDisposedException;
        }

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

                    if (!OnReceive(buffer.AsMemory(0, result.Count)))
                    {
                        return;
                    }
                }
            }
            catch (Exception e)
            {
                if (!IsDisposed && !IsDisconnectException(e))
                {
                    Log.Warning($"{e}");
                }

                Dispose(SessionDisconnectReason.NetworkError);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        private void SendPackStream(NetworkPackStream packStream)
        {
            _sendQueue.Enqueue(packStream);

            if (!_isSending)
            {
                _ = SendAsync();
            }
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
                while (!IsDisposed && _sendQueue.Count > 0)
                {
                    var packStream = _sendQueue.Dequeue();

                    try
                    {
                        await webSocket.SendAsync(
                            new ReadOnlyMemory<byte>(packStream.GetBuffer(), 0, (int)packStream.Position),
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
#endif
    }
}
