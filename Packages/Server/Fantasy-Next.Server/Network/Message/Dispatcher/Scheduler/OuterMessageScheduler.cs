using Fantasy.Exceptions;
using Fantasy.Network.Message;
using Fantasy.Stream;

namespace Fantasy.Network;

public sealed class OuterMessageScheduler(MessageDispatcher dispatcher) : INetworkMessageScheduler
{
    private readonly PingResponse _pingResponse = new PingResponse();

    /// <summary>
    /// 握手完成之前只接受握手请求：客户端把自己的协议版本放在 RpcId 的位置上，服务器回自己的版本。
    /// </summary>
    private static void Handshake(Session session, NetworkPackStream packStream)
    {
        var protocolCode = packStream.ProtocolCode;
        var clientVersion = packStream.RpcId;
        packStream.Return();

        if (protocolCode != FrameworkOpCode.HandshakeRequest)
        {
            // 旧版本的客户端不会握手，属于常见情况，只记警告。
            Log.Warning($"Session {session.RemoteEndPoint} sent ProtocolCode {protocolCode} before the handshake, disconnected.");
            session.Dispose();
            return;
        }

        session.SendHandshakeResponse();

        if (clientVersion != Packet.ProtocolVersion)
        {
            // 这里不主动断开：立刻断开的话响应可能还没发出去，客户端就不知道是版本不匹配。
            // 客户端收到响应后会自己断开；握手没完成的连接也发不了别的消息，不断开的话由空闲超时回收。
            Log.Warning($"Session {session.RemoteEndPoint} protocol version mismatch. client={clientVersion}, server={Packet.ProtocolVersion}");
            return;
        }

        session.IsHandshaked = true;
    }

    public void Scheduler(Session session, NetworkPackStream packStream)
    {
        if (!session.IsHandshaked)
        {
            Handshake(session, packStream);
            return;
        }

        var opCodeId = packStream.OpCodeIdStruct;
        
        // 客户端只能发外网协议：带内网标记的一律按恶意包处理，否则会被当成漫游消息转给目标 Scene 执行。
        if (opCodeId.Scope != ProtocolScope.Outer)
        {
            var protocolCode = packStream.ProtocolCode;
            packStream.Return();
            throw new MessageSchedulerException($"Client sent an inner ProtocolCode: {protocolCode}.");
        }

        switch (opCodeId.Protocol)
        {
            case OpCodeType.OuterPingRequest:
            {
                try
                {
                    _pingResponse.Now = session.LastReceiveTime;
                    session.Send(_pingResponse, packStream.RpcId);
                    return;
                }
                finally
                {
                    packStream.Return();
                }
            }
            case OpCodeType.OuterMessage:
            case OpCodeType.OuterRequest:
            {
                try
                {
                    dispatcher.MessageHandler(session, packStream);
                    return;
                }
                finally
                {
                    packStream.Return();
                }
            }
            case OpCodeType.OuterRoamingMessage:
            case OpCodeType.OuterRoamingRequest:
            {
                try
                {
                    var opCode = packStream.ProtocolCode;
                    if (!dispatcher.TryGetRoamingType(opCode, out var roamingType))
                    {
                        return;
                    }

                    var context = session.RoamingContext;
                    if (context == null)
                    {
                        dispatcher.SendFailRoamingResponse(session, opCode, FrameworkErrorCode.ErrRoamingNoRoute, packStream.RpcId);
                        return;
                    }

                    // 不反序列化：按路由把包原样转给目标端。
                    context.ForwardFromClient(session, roamingType, packStream);
                    return;
                }
                finally
                {
                    packStream.Return();
                }
            }
            default:
            {
                // 先取出要写进异常的信息，再把流还回池里：抛出后调用方只会关闭连接，不会归还它。
                var protocol = packStream.OpCodeIdStruct.Protocol;
                var protocolCode = packStream.ProtocolCode;
                packStream.Return();
                throw new MessageSchedulerException(
                    $"Unsupported outer protocol type {protocol} ProtocolCode: {protocolCode}.");
            }
        }
    }
}
