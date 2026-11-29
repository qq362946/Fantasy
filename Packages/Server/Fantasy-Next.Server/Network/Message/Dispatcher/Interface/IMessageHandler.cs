using Fantasy.Tasks;
// ReSharper disable InconsistentNaming

namespace Fantasy.Network;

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
            if (messageObject.AutoReturn)
            {
                messageObject.Dispose();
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

/// <summary>
/// 泛型消息RPC基类，实现了 <see cref="IMessageHandler"/> 接口，用于处理请求和响应类型的消息。
/// </summary>
public abstract class MessageRPC<TRequest, TResponse> : IMessageHandler where TRequest : class, IRequest
    where TResponse : class, IResponse, new()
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
        if (message is not TRequest request)
        {
            Log.Error($"消息类型转换错误: {message.GetType().Name} to {typeof(TRequest).Name}");
            if (message.AutoReturn)
            {
                message.Dispose();
            }
            return;
        }

        var response = ObjectPool<TResponse>.Rent();
        // reply 用池化对象承载，不再为每个请求分配闭包和委托。它只在 Run 执行期间有效。
        var reply = ObjectPool<RpcReply<TResponse>>.Rent().Initialize(session, response, rpcId);

        try
        {
            await Run(session, request, response, reply.Reply);
        }
        catch (Exception e)
        {
            Log.Error(e);

            if (!reply.IsReplied)
            {
                response.ErrorCode = FrameworkErrorCode.ErrRpcFail;
            }
        }
        finally
        {
            if (request.AutoReturn)
            {
                request.Dispose();
            }

            reply.Send();
            reply.Recycle();
        }
    }

    /// <summary>
    /// 运行消息处理逻辑。
    /// </summary>
    /// <param name="session">会话对象。</param>
    /// <param name="request">请求消息。</param>
    /// <param name="response">响应消息。</param>
    /// <param name="reply">发送响应的方法。只能在本方法执行期间调用（包括 await 之后），不要保存到方法结束之后再用：它是池化的，之后会被其他请求复用。</param>
    /// <returns>异步任务。</returns>
    protected abstract FTask Run(Session session, TRequest request, TResponse response, Action reply);
}