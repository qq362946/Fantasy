using Fantasy.Tasks;
// ReSharper disable InconsistentNaming

namespace Fantasy.Network;

/// <summary>
/// 表示内网对等消息处理器的接口。
/// </summary>
public interface IPeerMessageHandler
{
    /// <summary>
    /// 处理消息的方法。
    /// </summary>
    /// <param name="session">会话对象</param>
    /// <param name="entity">实体对象</param>
    /// <param name="rpcId">RPC标识</param>
    /// <param name="message">要处理的消息</param>
    /// <returns>异步任务。</returns>
    FTask Handle(Session session, IEntity entity, uint rpcId, IPeerMessage message);
}

/// <summary>
/// 泛型Peer基类，实现了 <see cref="IPeerMessageHandler"/> 接口，用于处理特定实体的Peer消息。
/// </summary>
/// <typeparam name="TEntity">实体类型。</typeparam>
/// <typeparam name="TMessage">Peer消息类型。</typeparam>
public abstract class Peer<TEntity, TMessage> : IPeerMessageHandler where TEntity : IEntity where TMessage : IPeerMessage
{
    /// <summary>
    /// 处理Peer消息的方法。
    /// </summary>
    /// <param name="session">会话对象。</param>
    /// <param name="entity">实体对象。</param>
    /// <param name="rpcId">RPC标识。</param>
    /// <param name="message">要处理的Address消息。</param>
    /// <returns>异步任务。</returns>
    public async FTask Handle(Session session, IEntity entity, uint rpcId, IPeerMessage message)
    {
        if (message is not TMessage peerMessage)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }
            
            throw new InvalidCastException($"Message type conversion error: {message.GetType().FullName} to {typeof(TMessage).Name}");
        }

        if (entity is not TEntity tEntity)
        {
            throw new InvalidCastException($"{this.GetType().Name} Address type conversion error: {entity.GetType().Name} to {typeof(TEntity).Name}");
        }

        try
        {
            await Run(tEntity, peerMessage);
        }
        finally
        {
            if (message.AutoReturn)
            {
                peerMessage.Dispose();
            }

            // rpcId 为 0 是广播发来的单向消息，发送方没有在等回执。
            if (rpcId != 0)
            {
                session.Send(PeerResponse.Create(), rpcId);
            }
        }
    }
    
    /// <summary>
    /// 运行Peer消息处理逻辑。
    /// </summary>
    /// <param name="entity">实体对象。</param>
    /// <param name="message">要处理的Address消息。</param>
    /// <returns>异步任务。</returns>
    protected abstract FTask Run(TEntity entity, TMessage message);
}

/// <summary>
/// 泛型PeerRPC基类，实现了 <see cref="IPeerMessageHandler"/> 接口。
/// </summary>
/// <typeparam name="TEntity">实体类型。</typeparam>
/// <typeparam name="TPeerRequest">Peer请求类型。</typeparam>
/// <typeparam name="TPeerResponse">Peer响应类型。</typeparam>
public abstract class PeerRPC<TEntity, TPeerRequest, TPeerResponse> : IPeerMessageHandler where TEntity : IEntity where TPeerRequest : IPeerRequest where TPeerResponse : class, IPeerResponse, new()
{
    /// <summary>
    /// 处理路由消息的方法。
    /// </summary>
    /// <param name="session">会话对象。</param>
    /// <param name="entity">实体对象。</param>
    /// <param name="rpcId">RPC标识。</param>
    /// <param name="message">要处理的Peer消息。</param>
    /// <returns>异步任务。</returns>
    public async FTask Handle(Session session, IEntity entity, uint rpcId, IPeerMessage message)
    {
        if (message is not TPeerRequest request)
        {
            message.Dispose();
            throw new InvalidCastException($"Message type conversion error: {message.GetType().FullName} to {typeof(TPeerRequest).Name}");
        }

        if (entity is not TEntity tEntity)
        {
            throw new InvalidCastException($"{this.GetType().Name} Address type conversion error: {entity.GetType().Name} to {typeof(TEntity).Name}");
        }
        
        var response = ObjectPool<TPeerResponse>.Rent();
        // reply 用池化对象承载，不再为每个请求分配闭包和委托。它只在 Run 执行期间有效。
        var reply = ObjectPool<RpcReply<TPeerResponse>>.Rent().Initialize(session, response, rpcId);

        try
        {
            await Run(tEntity, request, response, reply.Reply);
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
    /// 运行Peer消息处理逻辑。
    /// </summary>
    /// <param name="entity">实体对象。</param>
    /// <param name="request">请求Peer消息。</param>
    /// <param name="response">响应Peer消息。</param>
    /// <param name="reply">发送响应的方法。只能在本方法执行期间调用（包括 await 之后），不要保存到方法结束之后再用：它是池化的，之后会被其他请求复用。</param>
    /// <returns>异步任务。</returns>
    protected abstract FTask Run(TEntity entity, TPeerRequest request, TPeerResponse response, Action reply);
}

/// <summary>
/// 漫游单向消息的处理器基类。与 <see cref="Peer{TEntity,TMessage}"/> 不同，处理完不回执。
/// </summary>
/// <typeparam name="TEntity">接收消息的实体类型：Terminus 绑定了实体（BindEntity）时是那个实体的类型，没有绑定时是 Terminus。</typeparam>
/// <typeparam name="TMessage">漫游消息类型。</typeparam>
public abstract class Roaming<TEntity, TMessage> : IPeerMessageHandler where TEntity : IEntity where TMessage : IRoamingMessage
{
    /// <summary>
    /// 处理漫游消息。
    /// </summary>
    public async FTask Handle(Session session, IEntity entity, uint rpcId, IPeerMessage message)
    {
        try
        {
            if (message is not TMessage roamingMessage)
            {
                throw new InvalidCastException($"Message type conversion error: {message.GetType().FullName} to {typeof(TMessage).Name}");
            }

            if (entity is not TEntity tEntity)
            {
                throw new InvalidCastException($"{this.GetType().Name} Roaming type conversion error: {entity.GetType().Name} to {typeof(TEntity).Name}");
            }

            await Run(tEntity, roamingMessage);
        }
        finally
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }
        }
    }

    /// <summary>
    /// 处理漫游消息。
    /// </summary>
    /// <param name="entity">接收消息的实体。</param>
    /// <param name="message">漫游消息。</param>
    protected abstract FTask Run(TEntity entity, TMessage message);
}

/// <summary>
/// 漫游请求的处理器基类。
/// </summary>
/// <typeparam name="TEntity">接收请求的实体类型：Terminus 绑定了实体（BindEntity）时是那个实体的类型，没有绑定时是 Terminus。</typeparam>
/// <typeparam name="TRoamingRequest">漫游请求类型。</typeparam>
/// <typeparam name="TRoamingResponse">漫游响应类型。</typeparam>
public abstract class RoamingRPC<TEntity, TRoamingRequest, TRoamingResponse> : IPeerMessageHandler where TEntity : IEntity where TRoamingRequest : IRoamingRequest where TRoamingResponse : class, IRoamingResponse, new()
{
    /// <summary>
    /// 处理漫游请求。
    /// </summary>
    public async FTask Handle(Session session, IEntity entity, uint rpcId, IPeerMessage message)
    {
        if (message is not TRoamingRequest request)
        {
            message.Dispose();
            throw new InvalidCastException($"Message type conversion error: {message.GetType().FullName} to {typeof(TRoamingRequest).Name}");
        }

        var response = ObjectPool<TRoamingResponse>.Rent();
        var reply = ObjectPool<RpcReply<TRoamingResponse>>.Rent().Initialize(session, response, rpcId);

        try
        {
            if (entity is not TEntity tEntity)
            {
                throw new InvalidCastException($"{this.GetType().Name} Roaming type conversion error: {entity.GetType().Name} to {typeof(TEntity).Name}");
            }

            await Run(tEntity, request, response, reply.Reply);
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
    /// 处理漫游请求。
    /// </summary>
    /// <param name="entity">接收请求的实体。</param>
    /// <param name="request">漫游请求。</param>
    /// <param name="response">漫游响应。</param>
    /// <param name="reply">提前发送响应；只在 Run 执行期间有效。</param>
    protected abstract FTask Run(TEntity entity, TRoamingRequest request, TRoamingResponse response, Action reply);
}
