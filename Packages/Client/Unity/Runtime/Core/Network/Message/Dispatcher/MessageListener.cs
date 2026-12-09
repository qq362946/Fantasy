using System;
using System.Collections.Generic;
using Fantasy.Stream;

namespace Fantasy.Network
{
    /// <summary>
    /// Session.On / Session.Off 注册的推送监听表。每个 Session 一份，只在这个 Session 的线程上访问，所以不用加锁。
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
                    Handlers?.Invoke(session, message);
                }
                catch (Exception e)
                {
                    Log.Error(e);
                }
            }
        }

        private readonly Session _session;
        // 按协议号存，收包时用包头里的协议号查一次就够了。
        private readonly Dictionary<uint, Listener> _listeners = new Dictionary<uint, Listener>();

        public MessageListener(Session session)
        {
            _session = session;
        }

        // 强转只在这一处：按 T 的协议号取出对应的监听项，没有则返回 null。
        private Listener<T> Find<T>() where T : IMessage, new()
        {
            _listeners.TryGetValue(Listener<T>.OpCode, out var listener);
            return listener as Listener<T>;
        }

        public void Add<T>(Action<Session, T> handler) where T : IMessage, new()
        {
            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            var listener = Find<T>();

            if (listener == null)
            {
                listener = new Listener<T>();
                _listeners.Add(Listener<T>.OpCode, listener);
            }

            listener.Handlers += handler;
        }

        public void Remove<T>(Action<Session, T> handler) where T : IMessage, new()
        {
            var listener = Find<T>();

            if (listener == null)
            {
                return;
            }

            listener.Handlers -= handler;

            if (listener.Handlers == null)
            {
                _listeners.Remove(Listener<T>.OpCode);
            }
        }

        public void Clear() => _listeners.Clear();

        /// <summary>
        /// 把已经反序列化好的消息交给监听者，不回收消息。Message&lt;T&gt; 处理完后调用，和处理器共用同一份消息。
        /// </summary>
        public void Notify<T>(T message) where T : IMessage, new()
        {
            Find<T>()?.Invoke(_session, message);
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
}
