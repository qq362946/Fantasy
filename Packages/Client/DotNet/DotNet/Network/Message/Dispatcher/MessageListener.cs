using System.Collections.Concurrent;
using Fantasy.Stream;

// 读不加锁是故意的：ConcurrentDictionary 本身可以并发读，锁只用来让"查找 + 增删"这组写操作保持原子。
// ReSharper disable InconsistentlySynchronizedField

namespace Fantasy.Network;

/// <summary>
/// Session.On / Session.Off 注册的推送监听表，每个 Session 一份。
/// 注册和注销可以在任意线程调用（写操作加锁）；收包时在 Session 线程上无锁读取。
/// </summary>
internal sealed class MessageListener(Session session)
{
    private abstract class Listener
    {
        public abstract void Notify(Session session, NetworkPackStream packStream);
    }

    private sealed class Listener<T> : Listener where T : IMessage, new()
    {
        // 协议号只能从实例上取，每个消息类型只取一次。
        public static readonly uint OpCode = new T().OpCode();

        // 只在 MessageListener 的写锁里修改；Session 线程用 Volatile.Read 读取。
        public Action<Session, T> Handlers;

        public override void Notify(Session session, NetworkPackStream packStream)
        {
            var message = (T)session.ProtoBufSerialize.Deserialize(typeof(T), packStream);

            session.RaiseMessageReceived(message);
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
                Volatile.Read(ref Handlers)?.Invoke(session, message);
            }
            catch (Exception e)
            {
                Log.Error(e);
            }
        }
    }

    private readonly Lock _writeLock = new();
    // 按协议号存，收包时用包头里的协议号查一次就够了。
    private readonly ConcurrentDictionary<uint, Listener> _listeners = new();

    // 强转只在这一处：按 T 的协议号取出对应的监听项，没有则返回 null。
    private Listener<T> Find<T>() where T : IMessage, new()
    {
        return _listeners.GetValueOrDefault(Listener<T>.OpCode) as Listener<T>;
    }

    public void Add<T>(Action<Session, T> handler) where T : IMessage, new()
    {
        ArgumentNullException.ThrowIfNull(handler);

        lock (_writeLock)
        {
            var listener = Find<T>();

            if (listener == null)
            {
                listener = new Listener<T>();
                _listeners[Listener<T>.OpCode] = listener;
            }

            listener.Handlers += handler;
        }
    }

    public void Remove<T>(Action<Session, T> handler) where T : IMessage, new()
    {
        lock (_writeLock)
        {
            var listener = Find<T>();

            if (listener == null)
            {
                return;
            }

            listener.Handlers -= handler;

            if (listener.Handlers == null)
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
        Find<T>()?.Invoke(session, message);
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

        listener.Notify(session, packStream);
        return true;
    }
}
