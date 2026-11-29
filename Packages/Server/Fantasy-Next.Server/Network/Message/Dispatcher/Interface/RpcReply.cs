namespace Fantasy.Network;

/// <summary>
/// RPC 处理器里"发送响应"的回调（池化对象），供 MessageRPC / PeerRPC 使用。
/// <para>
/// 注意：<see cref="Reply"/> 只在本次请求的 Run 执行期间有效。处理器结束后本对象会归还到对象池并被其他请求复用，
/// 所以业务代码不能把 reply 保存下来留到 Run 结束之后再调用，否则可能让另一个请求提前发出响应。
/// </para>
/// </summary>
internal sealed class RpcReply<TResponse> : IObjectPool where TResponse : class, IResponse
{
    /// <summary>
    /// 传给 Run 的 reply 委托
    /// </summary>
    public readonly Action Reply;

    private uint _rpcId;
    private Session _session;
    private TResponse _response;

    public bool IsRented { get; set; }

    /// <summary>
    /// 是否已经发送过响应。归还到池之后保持为 true，这样在被再次租用之前，迟到的 reply 调用是无操作。
    /// </summary>
    public bool IsReplied { get; private set; } = true;

    public RpcReply()
    {
        Reply = Send;
    }

    public RpcReply<TResponse> Initialize(Session session, TResponse response, uint rpcId)
    {
        _session = session;
        _response = response;
        _rpcId = rpcId;
        IsReplied = false;
        return this;
    }

    /// <summary>
    /// 发送响应，只有第一次调用有效
    /// </summary>
    public void Send()
    {
        if (IsReplied)
        {
            return;
        }

        IsReplied = true;
        _session.Send(_response, _rpcId);
    }

    public void Recycle()
    {
        IsReplied = true;
        _session = null;
        _response = null;
        ObjectPool<RpcReply<TResponse>>.Return(this);
    }
}
