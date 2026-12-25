using Fantasy.Network.Message;
using Fantasy.Roaming;
using Fantasy.Stream;

namespace Fantasy.Network;

public sealed class InnerMessageScheduler(Scene scene, MessageDispatcher dispatcher, PeerMessenger peerMessenger) : INetworkMessageScheduler
{
    public void Scheduler(Session session, NetworkPackStream packStream)
    {
        try
        {
            Dispatch(session, packStream);
        }
        finally
        {
            packStream.Return();
        }
    }

    private void Dispatch(Session session, NetworkPackStream packStream)
    {
        var opCodeId = packStream.OpCodeIdStruct;

        // 内外网协议的类型编号是各自独立编排的（例如两边的 1 分别是 PeerMessage 和 OuterMessage），必须先区分范围。
        if (opCodeId.Scope == ProtocolScope.Outer)
        {
            DispatchOuter(session, packStream, opCodeId.Protocol);
            return;
        }

        switch (opCodeId.Protocol)
        {
            case OpCodeType.RoamingBroadcast when packStream.ProtocolCode == FrameworkOpCode.RoamingBroadcast:
                scene.RoamingScheduler.ForwardBroadcast(packStream);
                return;
            case OpCodeType.PeerMessage:
            case OpCodeType.PeerRequest:
            case OpCodeType.PeerRoamingMessage:
            case OpCodeType.PeerRoamingRequest:
            {
                // Post 和 Broadcast 使用 rpcId 0，目标不存在时也不回执。
                if (!DispatchToEntity(session, packStream) && opCodeId.Protocol != OpCodeType.PeerRoamingMessage &&
                    (opCodeId.Protocol != OpCodeType.PeerMessage || packStream.RpcId != 0))
                {
                    dispatcher.SendFailPeerResponse(session, packStream.ProtocolCode,
                        FrameworkErrorCode.ErrNotFoundPeer, packStream.RpcId);
                }

                return;
            }
            case OpCodeType.PeerResponse:
            case OpCodeType.PeerRoamingResponse:
            {
                if (dispatcher.TryDeserializePeerResponse(packStream, out var response))
                {
                    peerMessenger.OnResponse(packStream.RpcId, response);
                }
                else
                {
                    peerMessenger.OnUnknownResponse(packStream.RpcId, packStream.ProtocolCode);
                }

                return;
            }
        }
    }

    /// <summary>
    /// 把发给实体的消息交给处理器，由处理器委托完成反序列化。返回 false 表示目标实体不存在，怎么回执由调用方决定。
    /// </summary>
    private bool DispatchToEntity(Session session, NetworkPackStream packStream)
    {
        var opCode = packStream.ProtocolCode;
        Type messageType = null;

        // 正常情况下只查处理器这一张表。没有处理器时才查类型：不认识的协议直接忽略。
        if (!dispatcher.TryGetPeerMessageHandler(opCode, out var handler) && !dispatcher.TryGetOpCodeType(opCode, out messageType))
        {
            return true;
        }

        if (!scene.TryGetEntity(packStream.PeerId, out var entity))
        {
            return false;
        }

        if (handler == null)
        {
            // 认识这个协议，但本 Scene 没有处理器。
            throw dispatcher.UnhandledMessage(session, messageType);
        }

        handler(session, entity, packStream.RpcId, packStream).Coroutine();
        return true;
    }

    /// <summary>
    /// 内网上的外网协议只有三种来源：Gate 转来的客户端漫游消息、漫游请求的响应、目标端发给客户端的推送。
    /// </summary>
    private void DispatchOuter(Session session, NetworkPackStream packStream, uint protocol)
    {
        switch (protocol)
        {
            case OpCodeType.OuterRoamingMessage:
            case OpCodeType.OuterRoamingRequest:
            {
                // 客户端的消息体是 ProtoBuf，Gate 没有动过它；处理器委托按协议号知道该用哪种反序列化。
                if (!DispatchToEntity(session, packStream))
                {
                    dispatcher.SendFailRoamingResponse(session, packStream.ProtocolCode,
                        FrameworkErrorCode.ErrNotFoundPeer, packStream.RpcId);
                }

                return;
            }
            case OpCodeType.OuterRoamingResponse:
            {
                peerMessenger.OnForwardResponse(packStream.RpcId, packStream);
                return;
            }
            default:
            {
                // 目标端发给客户端的推送：地址是 RoamingContext，由它转给当前的 Session。
                if (scene.TryGetEntity(packStream.PeerId, out var entity) && entity is RoamingContext context)
                {
                    context.ForwardToClient(packStream);
                }

                return;
            }
        }
    }
}
