using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Fantasy.Exceptions;
using Fantasy.Network;
using Fantasy.Network.KCP;
using Fantasy.Network.Message;
using Fantasy.Serialize;

namespace Fantasy
{
    public sealed partial class Session
    {
        private static long _idCounter;
        private static readonly Dictionary<long, Session> Sessions = new();
    
        private Session()
        {
            while (true)
            {
                if (Sessions.ContainsKey(++_idCounter))
                {
                    continue;
                }

                Id = _idCounter;
                return;
            }
        }
    
        /// <summary>
        /// 断开连接。
        /// </summary>
        public void Dispose()
        {
            Client.CheckMainThread();

            if (IsDisposed)
            {
                return;
            }

            var context = Client.Context;
            if (context == null)
            {
                // Client 已关闭：Close 时已经释放了所有 Session。
                return;
            }

            context.Post(() =>
            {
                if (IsDisposed)
                {
                    return;
                }
            
                var id = Id;
                DisposeCore();
                Sessions.Remove(id);
            });
        }
    
        private void DisposeCore()
        {
            // 下面的步骤会同步触发别的代码（网络层让等待中的 Connect 失败、Disconnected 回调里调用 Client.Close），
            // 它们可能回头再来清理这个 Session：先标记已释放，重入时直接返回。
            if (IsDisposed)
            {
                return;
            }

            Id = 0;

            if (_network != null)
            {
                _network.Dispose();
                _network = null;
            }
            
            if (_heartbeatTimerId != 0)
            {
                Client.TimerScheduler?.Remove(_heartbeatTimerId);
                _heartbeatTimerId = 0;
            }
            
            // 释放监听者引用的对象（通常是 UI）。
            MessageListener?.Clear();
            
            if (ProtoBufSerialize != null)
            {
                Fantasy.Assembly.AssemblyLifecycle.Remove(ProtoBufSerialize);
            }

            if (MessageDispatcher != null)
            {
                Fantasy.Assembly.AssemblyLifecycle.Remove(MessageDispatcher);
            }

            // 还在握手就断开了：不认识握手协议的旧服务器会直接关闭连接。
            FailHandshake(new ObjectDisposedException(nameof(Session), "握手完成前连接已断开，服务器可能不支持协议版本握手。"));
            FailPendingCalls();
            RaiseDisconnected();

            MessageDispatcher = null;
            MessageListener = null;
            ProtoBufSerialize = null;
            _messageScheduler = null;
        }
    
        /// <summary>
        /// 创建独立的 Session 并建立连接。只能在主线程调用。
        /// </summary>
        /// <param name="remoteAddress">服务器地址。</param>
        /// <param name="networkProtocolType">网络协议。</param>
        /// <param name="connectTimeout">连接超时时间（毫秒）。</param>
        /// <param name="heartbeatInterval">心跳发送间隔（毫秒），要小于服务器的空闲超时时间（默认8000）；小于等于0时不发送心跳。</param>
        /// <param name="heartbeatTimeout">超过这么久（毫秒）没有收到服务器的任何数据就断开，原因为 HeartbeatTimeout；小于等于0时不检测。</param>
        /// <param name="maxReceivePerFrame">TCP 和 KCP 每帧最多读取 Socket 的次数，超出的留到下一帧，避免积压时一帧处理太久；小于等于0时不限制。KCP 每次读一个 UDP 包（不超过 470 字节），TCP 每次最多读 8KB。WebSocket 不使用。</param>
        public static async Task<Session> Connect(string remoteAddress, NetworkProtocolType networkProtocolType, int connectTimeout = 5000, int heartbeatInterval = 2000, int heartbeatTimeout = 8000, int maxReceivePerFrame = 0)
        {
            Client.CheckMainThread();
            var context = Client.Context;
            if (context == null)
            {
                throw new ObjectDisposedException(typeof(Client).FullName);
            }

            // 程序集还没注册完时协议和消息处理器都不可用；注册失败时在这里抛出原因。
            await Client.Initialized;

            var session = new Session { RemoteAddress = remoteAddress };
            var id = session.Id;
            Sessions.Add(id, session);

            try
            {
                // 初始化 protobuf 序列化器
                session.ProtoBufSerialize = await new ProtoBufSerialize().Initialize(session);
                // 初始化 网络消息分发器
                session.MessageDispatcher = await new MessageDispatcher().Initialize(session);
                // 初始化消息调度器
                session._messageScheduler = new ClientMessageScheduler(session);
                // 初始化消息监听器
                session.MessageListener = new MessageListener(session);

                switch (networkProtocolType)
                {
                    case NetworkProtocolType.TCP:
                    {
                        session._network = new TCPClientNetwork(session, context, maxReceivePerFrame);
                        break;
                    }
                    case NetworkProtocolType.KCP:
                    {
                        session._network = new KCPClientNetwork(session, context, maxReceivePerFrame);
                        break;
                    }
                    case NetworkProtocolType.WebSocket:
                    {
                        session._network = new WebSocketClientNetwork(session, context);
                        break;
                    }
                    default:
                    {
                        throw new NotSupportedException($"Unsupported network protocol: {networkProtocolType}.");
                    }
                }

                await session._network.Connect(remoteAddress, connectTimeout);
                // 连接期间 Client.Close 或 Dispose 了这个 Session。
                if (session.IsDisposed)
                {
                    throw new ObjectDisposedException(nameof(Session));
                }

                // 核对协议版本：一致之后才开始心跳，并把 Session 交给调用方。
                var serverVersion = await session.Handshake(connectTimeout);
                if (serverVersion != Packet.ProtocolVersion)
                {
                    throw new ProtocolVersionMismatchException(Packet.ProtocolVersion, serverVersion);
                }

                // 握手期间 Client.Close 或 Dispose 了这个 Session。
                if (session.IsDisposed)
                {
                    throw new ObjectDisposedException(nameof(Session));
                }

                session.StartHeartbeat(heartbeatInterval, heartbeatTimeout);
                return session;
            }
            catch
            {
                Sessions.Remove(id);

                if (!session.IsDisposed)
                {
                    session.DisposeCore();
                }

                throw;
            }
        }

        /// <summary>
        /// 当前所有 Session（Inspector 显示用）。
        /// </summary>
        public static IReadOnlyCollection<Session> All => Sessions.Values;

        /// <summary>
        /// 立即断开所有 Session，Disconnected 以 Local 原因触发。只能在主线程调用；Client.Close 会调用它。
        /// </summary>
        public static void CloseAll()
        {
            Client.CheckMainThread();

            foreach (var (id, session) in Sessions.ToArray())
            {
                session.DisposeCore();
                Sessions.Remove(id);
            }
        }

        private void FailPendingCalls()
        {
            var pending = Callback.Values.ToArray();
            Callback.Clear();

            foreach (var task in pending)
            {
                try
                {
                    task.SetException(new ObjectDisposedException(nameof(Session)));
                }
                catch (Exception error)
                {
                    Log.Error(error);
                }
            }
        }
    }
}
