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
        catch (Exception e)
        {
            // 内网连接是所有玩家共用的：一条消息出错只丢这一条，不能让异常走到 Session 的兜底把连接关掉。
            Log.Error(e);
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
            case OpCodeType.PeerMessage:
            case OpCodeType.PeerRequest:
            case OpCodeType.PeerRoamingMessage:
            case OpCodeType.PeerRoamingRequest:
            {
                // 漫游单向消息和广播（rpcId 为 0）不回执，找不到目标时直接丢弃。
                var error = DispatchToEntity(session, packStream);
                if (error != FrameworkErrorCode.Success && opCodeId.Protocol != OpCodeType.PeerRoamingMessage && packStream.RpcId != 0)
                {
                    dispatcher.SendFailPeerResponse(session, packStream.ProtocolCode, error, packStream.RpcId);
                }

                return;
            }
            case OpCodeType.RoamingBroadcast:
            {
                RoamingBroadcast.Forward(scene, packStream);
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
    /// 把发给实体的消息交给处理器，由处理器委托完成反序列化。返回错误码：目标实体不存在或处理出错时怎么回执由调用方决定。
    /// </summary>
    private uint DispatchToEntity(Session session, NetworkPackStream packStream)
    {
        var opCode = packStream.ProtocolCode;
        Type messageType = null;

        // 正常情况下只查处理器这一张表。没有处理器时才查类型：不认识的协议直接忽略。
        if (!dispatcher.TryGetPeerMessageHandler(opCode, out var handler) && !dispatcher.TryGetOpCodeType(opCode, out messageType))
        {
            return FrameworkErrorCode.Success;
        }

        if (!scene.TryGetEntity(packStream.PeerId, out var entity))
        {
            return FrameworkErrorCode.ErrNotFoundPeer;
        }

        if (handler == null)
        {
            // 认识这个协议，但本 Scene 没有处理器。
            throw dispatcher.UnhandledMessage(session, messageType);
        }

        try
        {
            handler(session, entity, packStream.RpcId, packStream).Coroutine();
            return FrameworkErrorCode.Success;
        }
        catch (Exception e)
        {
            // 包体反序列化失败，或处理器在第一个 await 之前抛异常：让请求方立刻收到失败，不用等超时。
            Log.Error(e);
            return FrameworkErrorCode.ErrRpcFail;
        }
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
                var error = DispatchToEntity(session, packStream);
                if (error != FrameworkErrorCode.Success)
                {
                    dispatcher.SendFailRoamingResponse(session, packStream.ProtocolCode, error, packStream.RpcId);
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
