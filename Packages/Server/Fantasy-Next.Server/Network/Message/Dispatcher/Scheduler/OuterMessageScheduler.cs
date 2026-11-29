using Fantasy.Exceptions;
using Fantasy.Network.Message;
using Fantasy.Stream;

namespace Fantasy.Network;

public sealed class OuterMessageScheduler(MessageDispatcher dispatcher) : INetworkMessageScheduler
{
    private readonly PingResponse _pingResponse = new PingResponse();

    public void Scheduler(Session session, NetworkPackStream packStream)
    {
        switch (packStream.OpCodeIdStruct.Protocol)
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
