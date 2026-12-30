// ReSharper disable CheckNamespace
// ReSharper disable InconsistentNaming
using System.Net;
using System.Net.Sockets;
using Fantasy.Exceptions;
using Fantasy.Helper;
using Fantasy.Stream;

namespace Fantasy.Network;

internal sealed class TCPClientNetwork(Scene scene, SynchronizationContext context, PeerSession session) : IPeerNetwork
{
    /// <summary>
    /// 建立连接最多等待多久（毫秒）。超过后放弃这次连接，在途的调用立刻失败。
    /// </summary>
    private const int ConnectTimeout = 5000;

    private bool _isSending;
    private bool _isDisposed;
    private bool _isConnected;
    private bool _isConnecting;
    private long _connectTimerId;
    
    private Socket _socket;
    private Memory<byte> _receiveBuffer;
    private InnerPacketParser _parser;
    private NetworkPackStream _sendingPackStream;

    private readonly byte[] _receiveBytes = new byte[8192];
    
    private readonly SocketAsyncEventArgs _sendArgs = new SocketAsyncEventArgs();
    private readonly SocketAsyncEventArgs _receiveArgs = new SocketAsyncEventArgs();
    private readonly SocketAsyncEventArgs _connectArgs = new SocketAsyncEventArgs();
    
    private readonly Queue<NetworkPackStream> _sendQueue = new Queue<NetworkPackStream>();
    private readonly CancellationTokenSource _cancellationTokenSource = new CancellationTokenSource();

    // Socket 完成回调要投递回 Scene 线程执行。这三个委托在 Connect 时创建一次并复用，
    // 避免每次收发完成都为 lambda 分配一个闭包和一个委托。
    private Action _onReceiveCompleted;
    private Action _onSendCompleted;
    private Action _onDisconnected;
    private Action _onConnectCompleted;
    private Action _onConnectTimeout;
    
    public IPEndPoint RemoteEndPoint { get; private set;}

    /// <summary>
    /// 发起连接并立刻返回，不阻塞调用线程（Scene 线程）。
    /// </summary>
    public void Connect(string remoteAddress)
    {
        if (_isConnected || _isConnecting)
        {
            throw new NotSupportedException("TCPClientNetwork Has already been Connected. If you want to call Connect again, please re instantiate it.");
        }
        
        RemoteEndPoint = IPEndPointHelper.Parse(remoteAddress, false);
        
        _socket = new Socket(RemoteEndPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        _socket.NoDelay = true;
        _socket.SetSocketBufferToOsLimit();

        _isConnecting = true;
        // 借用"正在发送"的标记挡住发送：连上之前 Send 只入队，不会去碰还没连好的 Socket。
        _isSending = true;

        _receiveBuffer = _receiveBytes;
        // 连上之前就可能有消息要打包进队列，所以解析器要先建好。
        _parser = new InnerPacketParser(scene);

        _onReceiveCompleted = OnReceiveCompleted;
        _onSendCompleted = OnSendCompleted;
        _onDisconnected = Dispose;
        _onConnectCompleted = OnConnectCompleted;
        _onConnectTimeout = OnConnectTimeout;

        _sendArgs.Completed += OnCompleted;
        _receiveArgs.Completed += OnCompleted;
        _connectArgs.Completed += OnCompleted;
        _connectArgs.RemoteEndPoint = RemoteEndPoint;

        _connectTimerId = scene.TimerScheduler.OnceTimer(ConnectTimeout, _onConnectTimeout);

        if (!_socket.ConnectAsync(_connectArgs))
        {
            // 即使同步完成也投递出去再处理：如果在这里就发现失败并释放，
            // 调用方（Scene.GetPeerSession）随后会把一个已经释放的会话登记进会话表。
            context.Post(_onConnectCompleted);
        }
    }

    private void OnConnectCompleted()
    {
        if (_isDisposed)
        {
            return;
        }

        if (_connectTimerId != 0)
        {
            scene.TimerScheduler.Remove(ref _connectTimerId);
        }

        _isConnecting = false;

        if (_connectArgs.SocketError != SocketError.Success)
        {
            Log.Error($"Unable to connect to the target:{RemoteEndPoint}，error:{_connectArgs.SocketError}");
            session.OnConnectFailed();
            Dispose();
            return;
        }

        _isConnected = true;
        session.OnConnected();
        StartReceive();

        if (!_isDisposed)
        {
            // 把连接期间排队的消息按顺序发出去；队列为空时它只是把"正在发送"的标记复位。
            StartSend();
        }
    }

    private void OnConnectTimeout()
    {
        _connectTimerId = 0;

        if (_isDisposed || _isConnected)
        {
            return;
        }

        Log.Error($"Unable to connect to the target:{RemoteEndPoint}，error:connect timed out after {ConnectTimeout} ms");
        session.OnConnectFailed();
        Dispose();
    }
    
    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }
        
        _isDisposed = true;
        
        if (!_cancellationTokenSource.IsCancellationRequested)
        {
            try
            {
                _cancellationTokenSource.Cancel();
            }
            catch (OperationCanceledException)
            {
                // 通常情况下，此处的异常可以忽略
            }
        }
        
        if (_connectTimerId != 0)
        {
            scene.TimerScheduler.Remove(ref _connectTimerId);
        }

        if (_socket != null)
        {
            if (_socket.Connected)
            {
                try
                {
                    _socket.Shutdown(SocketShutdown.Both);
                }
                catch
                {
                    // ignored
                }
            }

            // 连接还在进行中时，关闭 Socket 会让那次连接以错误结束。
            _socket.Dispose();
        }

        try
        {
            RemoteEndPoint = null;
            
            _parser?.Dispose();
            _sendArgs.Dispose();
            _receiveArgs.Dispose();
            _connectArgs.Dispose();
            
            while (_sendQueue.TryDequeue(out var packStream))
            {
                packStream.Return();
            }
        }
        finally
        {
            session.Dispose();
        }
    }

    #region Receive

    private void StartReceive()
    {
        while (!_cancellationTokenSource.IsCancellationRequested)
        {
            _receiveArgs.SetBuffer(_receiveBuffer);

            if (_socket.ReceiveAsync(_receiveArgs))
            {
                return;
            }
            
            if (!Receive(_receiveArgs))
            {
                return;
            }
        }
    }

    private bool Receive(SocketAsyncEventArgs asyncEventArgs)
    {
        if (asyncEventArgs.SocketError != SocketError.Success || asyncEventArgs.BytesTransferred == 0)
        {
            Dispose();
            return false;
        }
        
        var receiveBuffer = _receiveBuffer.Slice(0, asyncEventArgs.BytesTransferred);
        
        try
        {
            while (!_cancellationTokenSource.IsCancellationRequested)
            {
                if (!_parser.Parse(ref receiveBuffer, out var packStream))
                {
                    break;
                }

                session.OnReceive(packStream);
            }
        }
        catch (PacketParserException e)
        {
            Log.Warning($"RemoteAddress:{RemoteEndPoint} \n{e}");
            Dispose();
            return false;
        }
        catch (Exception e)
        {
            Log.Warning($"RemoteAddress:{RemoteEndPoint} \n{e}");
            Dispose();
            return false;
        }
        
        return true;
    }

    #endregion

    #region Send

    public void Send(NetworkPackStream packStream)
    {
        if (_isDisposed)
        {
            packStream.Return();
            return;
        }
        
        _sendQueue.Enqueue(packStream);
        
        if (!_isSending)
        {
            StartSend();
        }
    }

    public void Send<T>(T message, UInt128 peerId, uint rpcId) where T : IPeerMessage
    {
        if (_isDisposed)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }

        _sendQueue.Enqueue(_parser.Pack(ref rpcId, ref peerId, typeof(T), message));
        
        if (!_isSending)
        {
            StartSend();
        }
    }

    public void Send(IMessage message, Type messageType, UInt128 peerId, uint rpcId)
    {
        if (_isDisposed)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }
        
        _sendQueue.Enqueue(_parser.Pack(ref rpcId, ref peerId, messageType, message));
        
        if (!_isSending)
        {
            StartSend();
        }
    }

    private void StartSend()
    {
        _isSending = true;

        while (!_cancellationTokenSource.IsCancellationRequested && _sendQueue.TryDequeue(out var packStream))
        {
            _sendingPackStream = packStream;
            _sendArgs.SetBuffer(packStream.GetBuffer(), 0, (int)packStream.Position);
            
            if (SendAsync())
            {
                return;
            }
            
            if (!OnSend(_sendArgs))
            {
                return;
            }
        }
        
        _isSending = false;
    }
    
    /// <summary>
    /// 发起一次发送，返回 true 表示调用方到此为止：要么在等完成回调，要么 Socket 已经不可用。
    /// Socket 不可用时 SendAsync 会直接抛错、不会有完成回调，所以在这里归还正在发的包并关闭连接。
    /// </summary>
    private bool SendAsync()
    {
        try
        {
            return _socket.SendAsync(_sendArgs);
        }
        catch
        {
            _sendingPackStream.Return();
            _sendingPackStream = null;
            Dispose();
            return true;
        }
    }

    private bool OnSend(SocketAsyncEventArgs asyncEventArgs)
    {
        for (var i = 0; i < 10000; i++)
        {
            var sent = asyncEventArgs.BytesTransferred;
            var total = asyncEventArgs.Count;
            
            if (_isDisposed || asyncEventArgs.SocketError != SocketError.Success || sent == 0)
            {
                _sendingPackStream.Return();
                _sendingPackStream = null;
                Dispose();
                return false;
            }
            
            if (sent >= total)
            {
                _sendingPackStream.Return();
                _sendingPackStream = null;
                return true;
            }
            
            var newOffset = asyncEventArgs.Offset + sent;
            var remaining = total - sent;
                
            asyncEventArgs.SetBuffer(newOffset, remaining);
                
            if (SendAsync())
            {
                return false; 
            }
        }
        
        _sendingPackStream.Return();
        _sendingPackStream = null;
        Dispose();
        return false;
    }

    #endregion

    #region Scene线程（由网络线程投递过来执行）

    // 接收只会用 _receiveArgs，发送只会用 _sendArgs，所以这里直接用字段，不需要把参数捕获进闭包。

    private void OnReceiveCompleted()
    {
        if (_isDisposed)
        {
            return;
        }

        if (Receive(_receiveArgs))
        {
            StartReceive();
        }
    }

    private void OnSendCompleted()
    {
        if (OnSend(_sendArgs))
        {
            StartSend();
        }
    }

    #endregion

    #region 网络线程（由Socket底层产生的线程）

    private void OnCompleted(object sender, SocketAsyncEventArgs asyncEventArgs)
    {
        switch (asyncEventArgs.LastOperation)
        {
            case SocketAsyncOperation.Receive:
            {
                context.Post(_onReceiveCompleted);
                return;
            }
            case SocketAsyncOperation.Send:
            {
                context.Post(_onSendCompleted);
                return;
            }
            case SocketAsyncOperation.Disconnect:
            {
                context.Post(_onDisconnected);
                return;
            }
            case SocketAsyncOperation.Connect:
            {
                context.Post(_onConnectCompleted);
                return;
            }
            default:
            {
                throw new Exception($"Socket Error: {asyncEventArgs.LastOperation}");
            }
        }
    }

    #endregion
}