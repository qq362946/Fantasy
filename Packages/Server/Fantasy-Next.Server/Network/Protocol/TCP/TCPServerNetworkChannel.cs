using System.Buffers;
using System.Net;
using System.Net.Sockets;
using Fantasy.Exceptions;
using Fantasy.Stream;
// ReSharper disable InconsistentNaming
// ReSharper disable CheckNamespace

namespace Fantasy.Network.TCP;

internal sealed class TCPServerNetworkChannel : INetworkChannel
{
    private bool _isSending;
    private bool _receivePending;
    private NetworkPackStream _sendingPackStream;
    
    private Socket _socket;
    private Session _session;
    private IMessageParser _parser;
    
    private Memory<byte> _receiveBuffer;
    private readonly byte[] _rentReceiveBuffer = ArrayPool<byte>.Shared.Rent(8192);
    
    private readonly SocketAsyncEventArgs _sendArgs = new SocketAsyncEventArgs();
    private readonly SocketAsyncEventArgs _receiveArgs = new SocketAsyncEventArgs();
    
    private readonly Queue<NetworkPackStream> _sendQueue = new Queue<NetworkPackStream>();
    private readonly CancellationTokenSource _cancellationTokenSource = new CancellationTokenSource();
    
    private readonly Action _onReceiveCompleted;
    private readonly Action _onSendCompleted;
    private readonly Action _onDisconnected;

    public Scene Scene { get; private set;}
    public bool IsDisposed { get; private set; }
    public uint ChannelId { get; private set; }
    
    public NetworkTarget NetworkTarget { get; private set;}
    public IServerNetwork Network { get; private set; }

    public EndPoint RemoteEndPoint { get; private set;}
    public long LastReceiveTime => _session?.LastReceiveTime ?? 0;
    public SynchronizationContext Context { get; private set; }

    public TCPServerNetworkChannel(Scene scene, Socket socket, SynchronizationContext context, uint channelId, NetworkTarget networkTarget, IServerNetwork network)
    {
        _isSending = false;
        IsDisposed = false;
            
        Scene = scene;
        Context  = context;
        NetworkTarget = networkTarget;
            
        ChannelId = channelId;
        RemoteEndPoint = socket.RemoteEndPoint;
            
        _socket = socket;
        _socket.NoDelay = true;
            
        Network = network;
        Context = network.Context;
            
        _onReceiveCompleted = OnReceiveCompleted;
        _onSendCompleted = OnSendCompleted;
        _onDisconnected = Dispose;

        _sendArgs.Completed += OnCompleted;
        _receiveArgs.Completed += OnCompleted;

        _receiveBuffer = _rentReceiveBuffer;
            
        switch (NetworkTarget)
        {
            case NetworkTarget.Outer:
            {
                _parser = new OuterPacketParser(Scene);
                break;
            }
            case NetworkTarget.Inner:
            {
                _parser = new InnerPacketParser(Scene);
                break;
            }
        }

        _session = new Session(this, network.MessageScheduler, network.NetworkTarget);
    }
    
    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }
        
        IsDisposed = true;
        Network.RemoveChannel(ChannelId);
        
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
        
        _socket.Dispose();

        try
        {
            ChannelId = 0;
            _receiveBuffer = null;
            
            Scene = null;
            Network = null;
            _socket = null;
            RemoteEndPoint = null;

            if (_parser != null)
            {
                _parser.Dispose();
                _parser = null;
            }
           
            _sendArgs.Dispose();
            _receiveArgs.Dispose();
            
            if (!_receivePending)
            {
                ArrayPool<byte>.Shared.Return(_rentReceiveBuffer);
            }

            while (_sendQueue.TryDequeue(out var packStream))
            {
                packStream.Return();
            }
        }
        finally
        {
            _session.Dispose();
            _session = null;
        }
    }

    #region Receive

    public void StartReceive()
    {
        while (!_cancellationTokenSource.IsCancellationRequested)
        {
            _receiveArgs.SetBuffer(_receiveBuffer);

            if (_socket.ReceiveAsync(_receiveArgs))
            {
                _receivePending = true;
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
        // 这一次读取里可能有很多个包，接收时间只记一次。
        _session.MarkReceived();

        try
        {
            while (!_cancellationTokenSource.IsCancellationRequested)
            {
                if (!_parser.Parse(ref receiveBuffer, out var packStream))
                {
                    break;
                }

                _session.OnReceive(packStream);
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
        if (IsDisposed)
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

    public void Send<T>(T message, UInt128 peerId, uint rpcId) where T : IMessage
    {
        if (IsDisposed)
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
            
            if (IsDisposed || asyncEventArgs.SocketError != SocketError.Success || sent == 0)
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
        _receivePending = false;

        if (IsDisposed)
        {
            ArrayPool<byte>.Shared.Return(_rentReceiveBuffer);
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
                Context.Post(_onReceiveCompleted);
                return;
            }
            case SocketAsyncOperation.Send:
            {
                Context.Post(_onSendCompleted);
                return;
            }
            case SocketAsyncOperation.Disconnect:
            {
                Context.Post(_onDisconnected);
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
