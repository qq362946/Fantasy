using System;
using Fantasy.Tasks;

namespace Fantasy.Network
{
    /// <summary>
    /// 表示外网消息处理器的接口。
    /// </summary>
    public interface IMessageHandler
    {
        /// <summary>
        /// 处理消息的方法。
        /// </summary>
        /// <param name="session">会话对象。</param>
        /// <param name="rpcId">RPC标识。</param>
        /// <param name="message">要处理的消息。</param>
        /// <returns>异步任务。</returns>
        FTask Handle(Session session, uint rpcId, IMessage message);
    }

    /// <summary>
    /// 泛型消息基类，实现了 <see cref="IMessageHandler"/> 接口。
    /// </summary>
    public abstract class Message<T> : IMessageHandler where T : IMessage, new()
    {
        /// <summary>
        /// 处理消息的方法。
        /// </summary>
        /// <param name="session">会话对象。</param>
        /// <param name="rpcId">RPC标识。</param>
        /// <param name="message">要处理的消息。</param>
        /// <returns>异步任务。</returns>
        public async FTask Handle(Session session, uint rpcId, IMessage message)
        {
            if (message is not T messageObject)
            {
                Log.Error($"消息类型转换错误: {message.GetType().Name} to {typeof(T).Name}");
                if (message.AutoReturn)
                {
                    message.Dispose();
                }
                return;
            }
            
            session.RaiseMessageReceived(messageObject);

            try
            {
                await Run(session, messageObject);
            }
            catch (Exception e)
            {
                Log.Error(e);
            }
            finally
            {
                try
                {
                    // Session.On 的监听者和处理器共用这一份消息，在处理器跑完之后通知。Session 已释放时监听表为 null。
                    session.MessageListener?.Notify(messageObject);
                }
                finally
                {
                    if (messageObject.AutoReturn)
                    {
                        messageObject.Dispose();
                    }
                }
            }
        }

        /// <summary>
        /// 运行消息处理逻辑。
        /// </summary>
        /// <param name="session">会话对象。</param>
        /// <param name="message">要处理的消息。</param>
        /// <returns>异步任务。</returns>
        protected abstract FTask Run(Session session, T message);
    }
}
