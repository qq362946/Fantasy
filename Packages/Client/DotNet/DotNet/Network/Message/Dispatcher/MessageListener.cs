using System.Collections.Concurrent;
using Fantasy.Stream;

namespace Fantasy.Network;

/// <summary>
/// Session.On / Session.Off 注册的推送监听表，每个 Session 一份。
/// 注册和注销可以在任意线程调用（写操作加锁）；收包时在 Session 线程上无锁读取。
/// </summary>
internal sealed class MessageListener
{
    private abstract class Listener
    {
        public abstract void Notify(Session session, NetworkPackStream packStream);
    }

    private sealed class Listener<T> : Listener where T : IMessage, new()
    {
        // 协议号只能从实例上取，每个消息类型只取一次。
        public static readonly uint OpCode = new T().OpCode();

        public volatile Action<Session, T> Handlers;

        public override void Notify(Session session, NetworkPackStream packStream)
        {
            var message = (T)session.ProtoBufSerialize.Deserialize(typeof(T), packStream);

            Invoke(session, message);

            if (message.AutoReturn)
            {
                message.Dispose();
            }
        }

        public void Invoke(Session session, T message)
        {
            try
            {
                Handlers?.Invoke(session, message);
            }
            catch (Exception e)
            {
                Log.Error(e);
            }
        }
    }

    private readonly Session _session;
    private readonly Lock _writeLock = new();
    // 按协议号存，收包时用包头里的协议号查一次就够了。
    private readonly ConcurrentDictionary<uint, Listener> _listeners = new();

    public MessageListener(Session session)
    {
        _session = session;
    }

    public void Add<T>(Action<Session, T> handler) where T : IMessage, new()
    {
        ArgumentNullException.ThrowIfNull(handler);

        lock (_writeLock)
        {
            ((Listener<T>)_listeners.GetOrAdd(Listener<T>.OpCode, static _ => new Listener<T>())).Handlers += handler;
        }
    }

    public void Remove<T>(Action<Session, T> handler) where T : IMessage, new()
    {
        lock (_writeLock)
        {
            if (_listeners.TryGetValue(Listener<T>.OpCode, out var listener) && (((Listener<T>)listener).Handlers -= handler) == null)
            {
                _listeners.TryRemove(Listener<T>.OpCode, out _);
            }
        }
    }

    public void Clear()
    {
        lock (_writeLock)
        {
            _listeners.Clear();
        }
    }

    /// <summary>
    /// 把已经反序列化好的消息交给监听者，不回收消息。Message&lt;T&gt; 处理完后调用，和处理器共用同一份消息。
    /// </summary>
    public void Notify<T>(T message) where T : IMessage, new()
    {
        if (_listeners.TryGetValue(message.OpCode(), out var listener))
        {
            ((Listener<T>)listener).Invoke(_session, message);
        }
    }

    /// <summary>
    /// 没有 Message&lt;T&gt; 处理器时，从包里反序列化出消息交给监听者，然后回收。没有监听者时返回 false。
    /// </summary>
    public bool TryNotify(uint protocolCode, NetworkPackStream packStream)
    {
        if (!_listeners.TryGetValue(protocolCode, out var listener))
        {
            return false;
        }

        listener.Notify(_session, packStream);
        return true;
    }
}
