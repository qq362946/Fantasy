using System.Net.Sockets;
using Fantasy.Helper;
using Fantasy.Network.Message;
// ReSharper disable InconsistentNaming
// ReSharper disable CheckNamespace

namespace Fantasy.Network.TCP;

internal sealed class TCPServerNetwork : IServerNetwork
{
    private Socket _socket;
    
    private readonly Random _random = new Random();
    private readonly SocketAsyncEventArgs _acceptAsync = new SocketAsyncEventArgs();
    private readonly Dictionary<uint, INetworkChannel> _connectionChannel = new Dictionary<uint, INetworkChannel>();
    
    private readonly Action _onAcceptCompleted;
    private readonly Action _retryAccept;

    private long _idleTimerId;
    private readonly List<INetworkChannel> _idleChannels = new List<INetworkChannel>();

    public Scene Scene { get; private set;}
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

    internal TCPServerNetwork(Scene scene, SynchronizationContext context, NetworkTarget networkTarget)
    {
        Scene = scene;
        Context = context;
        NetworkTarget = networkTarget;

        _onAcceptCompleted = OnAcceptCompleted;
        _retryAccept = AcceptAsync;
        
        switch (NetworkTarget)
        {
            case NetworkTarget.Outer:
            {
                MessageScheduler = new OuterMessageScheduler(Scene.MessageDispatcher);
                // 只有外网连接检测空闲；内网服务器之间的连接不检测。
                // 计时器只能在 Scene 线程上操作，所以投递过去再创建。
                Context.Post(StartIdleCheck);
                break;
            }
            case NetworkTarget.Inner:
            {
                MessageScheduler = new InnerMessageScheduler(Scene, Scene.MessageDispatcher, Scene.PeerMessenger);
                break;
            }
        }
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
        
        _acceptAsync.Completed += OnCompleted;
        AcceptAsync();
    }

    public void RemoveChannel(uint channelId)
    {
        _connectionChannel.Remove(channelId);
    }

    private void StartIdleCheck()
    {
        // 任意一项小于等于 0 表示不检测。
        if (IsDisposed || Config.Session.IdleTimeout <= 0 || Config.Session.IdleInterval <= 0)
        {
            return;
        }

        _idleTimerId = Scene.TimerScheduler.RepeatedTimer(Config.Session.IdleInterval, CheckIdle);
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
        
        foreach (var networkChannel in _connectionChannel.Values.ToArray())
        {
            networkChannel.Dispose();
        }
        
        _connectionChannel.Clear();

        // 关闭监听 Socket 会结束挂起的 Accept，先退订以免关闭操作触发业务回调。
        _acceptAsync.Completed -= OnCompleted;

        if (_socket != null)
        {
            _socket.Dispose();
            _socket = null;
        }
        
        _acceptAsync.Dispose();
        
        Scene = null;
        Context = null;
        MessageScheduler = null;
        NetworkTarget = NetworkTarget.None;
    }

    /// <summary>
    /// 发起接受连接，并把已经同步完成的连接逐个处理掉，直到有一次需要异步等待为止。
    /// </summary>
    private void AcceptAsync()
    {
        while (!IsDisposed)
        {
            _acceptAsync.AcceptSocket = null;

            if (_socket.AcceptAsync(_acceptAsync))
            {
                // 异步进行中：完成时由 OnCompleted 投递 OnAcceptCompleted 接着处理。
                return;
            }

            if (!OnAcceptComplete(_acceptAsync))
            {
                // Accept 本身出错时往往会立刻再次失败。
                // 这里不原地重试，而是排到队列后面再试，让 Scene 线程先处理其他工作。
                Context.Post(_retryAccept);
                return;
            }
        }
    }

    /// <summary>
    /// 异步 Accept 完成后在 Scene 线程上执行：处理这个连接，然后继续接受下一个。
    /// </summary>
    private void OnAcceptCompleted()
    {
        if (IsDisposed)
        {
            return;
        }

        OnAcceptComplete(_acceptAsync);
        AcceptAsync();
    }

    /// <summary>
    /// 处理一次已完成的 Accept。返回 false 表示 Accept 本身出错。
    /// </summary>
    private bool OnAcceptComplete(SocketAsyncEventArgs asyncEventArgs)
    {
        var acceptSocket = asyncEventArgs.AcceptSocket;
        TCPServerNetworkChannel channel = null;

        try
        {
            if (asyncEventArgs.SocketError != SocketError.Success)
            {
                Log.Error($"Socket Accept Error: {asyncEventArgs.SocketError}");
                return false;
            }

            if (acceptSocket == null)
            {
                return true;
            }

            var channelId = ChannelId;
            channel = new TCPServerNetworkChannel(
                Scene, acceptSocket, Context, channelId, NetworkTarget, this);

            _connectionChannel.Add(channelId, channel);
            channel.StartReceive();
            return true;
        }
        catch (Exception e)
        {
            // 单个连接初始化失败不能让监听停下来：记录后继续接受后面的连接。
            Log.Error(e);
            channel?.Dispose();
            return true;
        }
        finally
        {
            if (channel == null)
            {
                acceptSocket?.Dispose();
            }
        }
    }

    #region 网络线程（由Socket底层产生的线程）

    private void OnCompleted(object sender, SocketAsyncEventArgs asyncEventArgs)
    {
        if (IsDisposed)
        {
            return;
        }

        if (asyncEventArgs.LastOperation != SocketAsyncOperation.Accept)
        {
            throw new Exception($"Socket Accept Error: {asyncEventArgs.LastOperation}");
        }
        
        Context.Post(_onAcceptCompleted);
    }

    #endregion
}
