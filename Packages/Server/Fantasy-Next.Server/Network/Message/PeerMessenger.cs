using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Fantasy.Collections;
using Fantasy.Exceptions;
using Fantasy.IdFactory;
using Fantasy.Network.Message;
using Fantasy.Stream;
using Fantasy.Tasks;

namespace Fantasy.Network;

public sealed class PeerMessenger(Scene scene)
{
    /// <summary>
    /// 等待对端响应的 RPC 记录。记录按登记顺序相连，表头最早到期。
    /// </summary>
    private struct PendingRpc
    {
        /// <summary>
        /// 调用方等待的任务。收到回包时返回响应，超时时以异常结束。
        /// Call 登记的是 FTask&lt;IPeerResponse&gt;，Send 登记的是 FTask（见 <see cref="IsSend"/>）。
        /// </summary>
        public object Callback;

        /// <summary>
        /// 是否由 Send 登记。Send 不把响应交给调用方：收到回包时在这里检查错误码并释放响应，
        /// </summary>
        public bool IsSend;

        /// <summary>
        /// 目标 peerId。Send 用它生成错误信息；连接断开时用其中的 SceneId 找出发往那个 Scene 的等待记录。
        /// </summary>
        public UInt128 PeerId;

        /// <summary>
        /// 请求消息的实际类型，用于在超时异常中标识消息。
        /// </summary>
        public Type RequestType;

        /// <summary>
        /// 以 <see cref="Environment.TickCount64"/> 为基准的到期时刻，单位为毫秒。
        /// </summary>
        public long Deadline;

        /// <summary>
        /// 上一条待响应 RPC 的 ID。为 0 时，当前记录是表头。
        /// </summary>
        public uint PreviousId;

        /// <summary>
        /// 下一条待响应 RPC 的 ID。为 0 时，当前记录是表尾。
        /// </summary>
        public uint NextId;
        /// <summary>
        /// 是否是替客户端转发的漫游请求：此时 Callback 是发起请求的 Session，响应原样转回给它。
        /// </summary>
        public bool IsForward;
        /// <summary>
        /// 转发请求在客户端那一侧的 rpcId。
        /// </summary>
        public uint OriginRpcId;
        /// <summary>
        /// 转发请求的 OpCode，失败时用它找到对应的响应类型。
        /// </summary>
        public uint RequestOpCode;
    }

    /// <summary>
    /// 超时时间（毫秒）。
    /// </summary>
    private const int Timeout = 20000;
    
    private uint _rpcId;
    private uint _headId;
    private long _headDeadline;
    private uint _tailId;
    
    private readonly Dictionary<uint, PendingRpc> _requestCallback = new();
    
    public FTask Send<T>(UInt128 peerId, T message) where T : IPeerMessage
    {
        var callback = FTask.Create();

        try
        {
            Dispatch(peerId, message, callback, true);
        }
        catch (Exception e)
        {
            callback.SetException(e);
        }

        return callback;
    }

    public FTask<IPeerResponse> Call<T>(UInt128 peerId, T message) where T : IPeerMessage
    {
        var callback = FTask<IPeerResponse>.Create();
        Dispatch(peerId, message, callback, false);
        return callback;
    }

    /// <summary>
    /// 单向投递一条内网通知，不登记回调，也不等待目标回执。
    /// </summary>
    public void Post(UInt128 peerId, IPeerMessage message)
    {
        Post(peerId, message, message.GetType(), checkPeer: true);
    }

    /// <summary>
    /// 将同一条内网通知投递到多个地址。只序列化一次，按地址去重，返回提交数，不等待回执。
    /// </summary>
    public int Broadcast(IEnumerable<UInt128> peerIds, IPeerMessage message)
    {
        using var packet = new BroadcastPacket(message, ProtocolScope.Inner);
        if (peerIds is IReadOnlyList<UInt128> { Count: 1 } list)
        {
            var id = list[0];
            ArgumentOutOfRangeException.ThrowIfZero(id);
            var session = scene.GetPeerSession(ref id);
            session.Send(packet.EncodeSingle(scene, id));
            return 1;
        }

        using var lease = HashSetPool<UInt128>.Rent(out var seen);
        foreach (var id in peerIds)
        {
            ArgumentOutOfRangeException.ThrowIfZero(id);
            if (!seen.Add(id))
            {
                continue;
            }

            var peerId = id;
            var session = scene.GetPeerSession(ref peerId);
            var copy = Packet.Copy(packet.GetPacket(scene).SendBuffer.AsSpan());
            RoamingPacket.SetPeerId(copy, peerId);
            session.Send(copy);
        }
        return seen.Count;
    }

    #region Roaming

    /// <summary>
    /// 发送一条不需要回执的消息；序列化方式由消息的 OpCode 决定。
    /// </summary>
    internal void Post(UInt128 peerId, IMessage message, Type messageType, bool checkPeer = false)
    {
        PeerSession session;
        try
        {
            // Terminus.SendToClient 经内网投递 Outer 消息，保留原来的协议类型。
            if (checkPeer)
            {
                ArgumentOutOfRangeException.ThrowIfZero(peerId);
                Packet.CheckNotification(message.OpCode(), ProtocolScope.Inner);
            }
            session = scene.GetPeerSession(ref peerId);
        }
        catch
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }
            throw;
        }
        session.Send(message, messageType, peerId, 0);
    }

    /// <summary>
    /// 发送一个已经打好的包。
    /// </summary>
    internal void Post(UInt128 peerId, NetworkPackStream packStream)
    {
        scene.GetPeerSession(ref peerId).Send(packStream);
    }

    /// <summary>
    /// 登记一条替客户端转发的漫游请求，返回转发时使用的 rpcId。
    /// </summary>
    internal uint AddForward(Session origin, uint originRpcId, uint requestOpCode, UInt128 peerId)
    {
        var rpcId = AddPending(origin, null, false, peerId);
        ref var pending = ref CollectionsMarshal.GetValueRefOrNullRef(_requestCallback, rpcId);
        pending.IsForward = true;
        pending.OriginRpcId = originRpcId;
        pending.RequestOpCode = requestOpCode;
        return rpcId;
    }

    /// <summary>
    /// 转发请求的响应到了：把包原样转回给发起请求的 Session。不接管 response 的所有权。
    /// </summary>
    internal void OnForwardResponse(uint rpcId, NetworkPackStream response)
    {
        if (!TryRemove(rpcId, out var pending) || !pending.IsForward)
        {
            return;
        }

        var origin = Unsafe.As<Session>(pending.Callback);

        if (!origin.IsDisposed)
        {
            origin.Send(RoamingPacket.RepackOuter(response, pending.OriginRpcId));
        }
    }

    /// <summary>
    /// 结束一条转发请求，并给发起请求的 Session 回带指定错误码的响应。
    /// </summary>
    internal void FailForward(uint rpcId, uint error)
    {
        if (TryRemove(rpcId, out var pending) && pending.IsForward)
        {
            FailForward(in pending, error);
        }
    }

    private void FailForward(in PendingRpc pending, uint error = FrameworkErrorCode.ErrPeerRpcFail)
    {
        scene.MessageDispatcher.SendFailRoamingResponse(Unsafe.As<Session>(pending.Callback), pending.RequestOpCode, error, pending.OriginRpcId);
    }

    #endregion

    private void Dispatch<T>(UInt128 peerId, T message, object callback, bool isSend) where T : IPeerMessage
    {
        if (peerId == 0)
        {
            message.Dispose();
            throw new ArgumentOutOfRangeException(nameof(peerId), peerId, "Peer ID cannot be zero.");
        }
        
        var peerSession = scene.GetPeerSession(ref peerId);
        var rpcId = AddPending(callback, typeof(T), isSend, peerId);

        try
        {
            peerSession.Send(message, peerId, rpcId);
        }
        catch
        {
            TryRemove(rpcId, out _);
            throw;
        }
    }

    private uint AddPending(object callback, Type requestType, bool isSend, UInt128 peerId)
    {
        var pending = new PendingRpc
        {
            Callback = callback,
            RequestType = requestType,
            Deadline = Environment.TickCount64 + Timeout,
            PreviousId = _tailId,
            IsSend = isSend,
            PeerId = peerId
        };

        if (_rpcId == uint.MaxValue)
        {
            _rpcId = 0;
        }

        var rpcId = ++_rpcId;
        _requestCallback.Add(rpcId, pending);

        if (_tailId == 0)
        {
            _headId = rpcId;
            _headDeadline = pending.Deadline;
        }
        else
        {
            ref var tail = ref CollectionsMarshal.GetValueRefOrNullRef(_requestCallback, _tailId);
            tail.NextId = rpcId;
        }

        _tailId = rpcId;
        return rpcId;
    }

    private bool TryRemove(uint id, out PendingRpc pending)
    {
        if (!_requestCallback.Remove(id, out pending))
        {
            return false;
        }

        if (pending.PreviousId == 0)
        {
            _headId = pending.NextId;
            if (_headId == 0)
            {
                _tailId = 0;
                _headDeadline = 0;
            }
            else
            {
                ref var head = ref CollectionsMarshal.GetValueRefOrNullRef(_requestCallback, _headId);
                head.PreviousId = 0;
                _headDeadline = head.Deadline;
            }

            return true;
        }

        ref var previous = ref CollectionsMarshal.GetValueRefOrNullRef(_requestCallback, pending.PreviousId);
        previous.NextId = pending.NextId;
        if (pending.NextId == 0)
        {
            _tailId = pending.PreviousId;
        }
        else
        {
            ref var next = ref CollectionsMarshal.GetValueRefOrNullRef(_requestCallback, pending.NextId);
            next.PreviousId = pending.PreviousId;
        }

        return true;
    }

    internal void OnResponse(uint rpcId, IPeerResponse response)
    {
        if (!TryRemove(rpcId, out var pending))
        {
            response.Dispose();
            return;
        }

        if (pending.IsForward)
        {
            response.Dispose();
            return;
        }

        // Callback 的实际类型由 IsSend 决定，登记时就是这么放进去的，不需要再做类型检查。
        if (!pending.IsSend)
        {
            Unsafe.As<FTask<IPeerResponse>>(pending.Callback).SetResult(response);
            return;
        }

        var errorCode = response.ErrorCode;
        response.Dispose();
        var callback = Unsafe.As<FTask>(pending.Callback);

        if (errorCode == FrameworkErrorCode.Success)
        {
            callback.SetResult();
        }
        else
        {
            callback.SetException(new InvalidOperationException(
                $"No communication network was found for target peerId {pending.PeerId} when sending {pending.RequestType.FullName} (error code {errorCode})."));
        }
    }

    /// <summary>
    /// 收到了响应，但本 Scene 不认识它的协议号（协议定义里没有标注这个 Scene），没法反序列化。
    /// 让等它的调用立刻以异常结束，而不是等到 RPC 超时（20 秒）；没有调用在等时直接丢弃。
    /// </summary>
    internal void OnUnknownResponse(uint rpcId, uint protocolCode)
    {
        if (!TryRemove(rpcId, out var pending))
        {
            return;
        }

        if (pending.IsForward)
        {
            FailForward(in pending);
            return;
        }

        var exception = new InvalidOperationException(
            $"{pending.RequestType.FullName} 的响应（协议号 {protocolCode}）不能在 Scene '{scene.SceneType}' 上反序列化：" +
            $"这个协议没有标注 '{scene.SceneType}'，在协议定义里给它加上这个 Scene。");

        if (pending.IsSend)
        {
            Unsafe.As<FTask>(pending.Callback).SetException(exception);
        }
        else
        {
            Unsafe.As<FTask<IPeerResponse>>(pending.Callback).SetException(exception);
        }
    }

    /// <summary>
    /// 通往某个 Scene 的连接已经断开：让所有发往那个 Scene、还在等待响应的调用立刻以异常结束。
    /// </summary>
    /// <remarks>
    /// 连接断开后响应不可能再到达，继续等只会白白耗到 RPC 超时（20 秒）。
    /// 由 PeerSession 在释放时调用；连接断开是低频事件，所以这里直接把等待链表走一遍。
    /// </remarks>
    /// <param name="sceneId">连接断开的目标 Scene 的 Id。</param>
    internal void OnPeerSessionClosed(uint sceneId)
    {
        if (_headId == 0)
        {
            return;
        }

        using (ListPool<uint>.Rent(out var rpcIds))
        {
            // 先把要结束的记录找齐，再逐个处理：SetException 会同步执行续体，
            // 续体里可能再次发起调用（重连后发往同一个 Scene），那些新调用不属于这次断开。
            for (var rpcId = _headId; rpcId != 0;)
            {
                ref var pending = ref CollectionsMarshal.GetValueRefOrNullRef(_requestCallback, rpcId);

                if (PeerIdStruct.GetSceneId(ref pending.PeerId) == sceneId)
                {
                    rpcIds.Add(rpcId);
                }

                rpcId = pending.NextId;
            }

            foreach (var rpcId in rpcIds)
            {
                // 前面某个续体可能已经让这条记录结束了（例如它恰好同时超时）。
                if (!TryRemove(rpcId, out var pending))
                {
                    continue;
                }

                if (pending.IsForward)
                {
                    FailForward(in pending);
                    continue;
                }

                var exception = new PeerDisconnectedException(sceneId,
                    $"{pending.RequestType.FullName} failed: the connection to scene {sceneId} was closed before a response arrived.");

                try
                {
                    if (pending.IsSend)
                    {
                        Unsafe.As<FTask>(pending.Callback).SetException(exception);
                    }
                    else
                    {
                        Unsafe.As<FTask<IPeerResponse>>(pending.Callback).SetException(exception);
                    }
                }
                catch (Exception e)
                {
                    // 一个调用方的续体出错，不能影响其余等待者被通知。
                    Log.Error(e);
                }
            }
        }
    }

    internal void CheckTimeouts(long now)
    {
        while (_headId != 0 && _headDeadline <= now)
        {
            TryRemove(_headId, out var pending);

            if (pending.IsForward)
            {
                FailForward(in pending);
                continue;
            }

            var exception = new TimeoutException($"{pending.RequestType.FullName} timed out after {Timeout} ms.");

            if (pending.IsSend)
            {
                Unsafe.As<FTask>(pending.Callback).SetException(exception);
            }
            else
            {
                Unsafe.As<FTask<IPeerResponse>>(pending.Callback).SetException(exception);
            }
        }
    }

    internal void Close()
    {
        _requestCallback.Clear();
        _headId = 0;
        _tailId = 0;
        _headDeadline = 0;
    }
}
