using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Sockets;
using Fantasy.Exceptions;
using Fantasy.Helper;
using Fantasy.Stream;
using Fantasy.Tasks;
// ReSharper disable InconsistentNaming
// ReSharper disable CheckNamespace

namespace Fantasy.Network
{
    internal sealed class TCPClientNetwork : INetwork
    {
        private readonly Session session;
        private readonly SynchronizationContext context;

        public TCPClientNetwork(Session session, SynchronizationContext context)
        {
            this.session = session;
            this.context = context;
        }

        private bool _isSending;
    
        private Socket _socket;
        private Memory<byte> _receiveBuffer;
        private OuterPacketParser _parser;
        private NetworkPackStream _sendingPackStream;
    
        private readonly byte[] _receiveBytes = new byte[8192];
    
        private readonly SocketAsyncEventArgs _sendArgs = new SocketAsyncEventArgs();
        private readonly SocketAsyncEventArgs _receiveArgs = new SocketAsyncEventArgs();
    
        private readonly Queue<NetworkPackStream> _sendQueue = new Queue<NetworkPackStream>();
        private readonly CancellationTokenSource _cancellationTokenSource = new CancellationTokenSource();
    
        private Action _onReceiveCompleted;
        private Action _onSendCompleted;
        private Action _onDisconnected;
    
        private bool IsDisposed { get; set; }
        private bool IsConnected { get; set; }

        public async FTask<bool> Connect(string remoteAddress, int connectTimeout)
        {
            if (IsConnected)
            {
                throw new NotSupportedException("TCPClientNetwork Has already been Connected. If you want to call Connect again, please re instantiate it.");
            }
        
            var remoteEndPoint = IPEndPointHelper.Parse(remoteAddress, false);
        
            _socket = new Socket(remoteEndPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            _socket.NoDelay = true;
            _socket.SetSocketBufferToOsLimit();
        
            var tcs = FTask<bool>.Create();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(connectTimeout));

            try
            {
                // .NET Standard 2.1 的 ConnectAsync 不接受 CancellationToken，用 WhenAny 实现超时。
                var connectTask = _socket.ConnectAsync(remoteEndPoint);
                if (await Task.WhenAny(connectTask, Task.Delay(Timeout.Infinite, timeout.Token)) != connectTask)
                {
                    // 超时后 finally 会关闭 Socket，连接任务随之失败，这里把它的异常标记为已观察。
                    _ = connectTask.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    throw new OperationCanceledException(timeout.Token);
                }

                await connectTask;

                context.Post(() =>
                {
                    IsConnected = true;

                    _onReceiveCompleted = OnReceiveCompleted;
                    _onSendCompleted = OnSendCompleted;
                    _onDisconnected = Dispose;
                
                    _sendArgs.Completed += OnCompleted;
                    _receiveArgs.Completed += OnCompleted;
                
                    _receiveBuffer = _receiveBytes;
                    _parser = new OuterPacketParser(session);
                
                    StartReceive();
                    tcs.SetResult(true);
                });

                // 等接收初始化完成后再进入 finally，避免误关已连接的 Socket。
                return await tcs;
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                context.Post(() =>
                {
                    tcs.SetResult(false);
                });
                await tcs;
                throw new TimeoutException($"连接超时：{remoteAddress}，等待 {connectTimeout}ms");
            }
            catch (SocketException e)
            {
                // ConnectionRefused、NetworkUnreachable、TimedOut 等。
                context.Post(() =>
                {
                    Log.Error($"连接失败：{remoteAddress}，错误：{e.SocketErrorCode}");
                    tcs.SetResult(false);
                });
                await tcs;
                throw;
            }
            finally
            {
                if (!IsConnected)
                {
                    _socket.Dispose();
                }
            }
        }
    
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
                _parser?.Dispose();
                _sendArgs.Dispose();
                _receiveArgs.Dispose();
            
                while (_sendQueue.TryDequeue(out var packStream))
                {
                    packStream.Return();
                }
            }
            finally
            {
                session.Dispose(reason);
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
                // 0 字节且没有错误，表示远端正常关闭。
                Dispose(asyncEventArgs.SocketError == SocketError.Success
                    ? SessionDisconnectReason.RemoteClosed
                    : SessionDisconnectReason.NetworkError);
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
                Log.Warning($"{e}");
                Dispose(SessionDisconnectReason.ProtocolError);
                return false;
            }
            catch (Exception e)
            {
                Log.Warning($"{e}");
                Dispose(SessionDisconnectReason.ProtocolError);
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
    
        public void Send<T>(uint rpcId, T message) where T : IMessage
        {
            if (IsDisposed)
            {
                if (message.AutoReturn)
                {
                    message.Dispose();
                }
                return;
            }

            _sendQueue.Enqueue(_parser.Pack(ref rpcId, typeof(T), message));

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
            
                if (_socket.SendAsync(_sendArgs))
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
                    Dispose(SessionDisconnectReason.NetworkError);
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
                
                if (_socket.SendAsync(asyncEventArgs))
                {
                    return false; 
                }
            }
        
            _sendingPackStream.Return();
            _sendingPackStream = null;
            Dispose(SessionDisconnectReason.NetworkError);
            return false;
        }

        #endregion

        #region 上下文线程（由网络线程投递过来执行）

        // 接收只会用 _receiveArgs，发送只会用 _sendArgs，所以这里直接用字段，不需要把参数捕获进闭包。

        private void OnReceiveCompleted()
        {
            if (IsDisposed)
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
                default:
                {
                    throw new Exception($"Socket Error: {asyncEventArgs.LastOperation}");
                }
            }
        }

        #endregion
    }
}
