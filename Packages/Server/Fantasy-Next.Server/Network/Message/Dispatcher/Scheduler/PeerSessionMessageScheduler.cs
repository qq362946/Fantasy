using Fantasy.Network.Message;
using Fantasy.Stream;

namespace Fantasy.Network;

public sealed class PeerSessionMessageScheduler(MessageDispatcher dispatcher, PeerMessenger peerMessenger)
{
    public void Scheduler(NetworkPackStream packStream)
    {
        try
        {
            var opCodeId = packStream.OpCodeIdStruct;

            if (opCodeId.Scope == ProtocolScope.Outer)
            {
                // 替客户端转发的漫游请求的响应：不反序列化，原样转回客户端。
                if (opCodeId.Protocol == OpCodeType.OuterRoamingResponse)
                {
                    peerMessenger.OnForwardResponse(packStream.RpcId, packStream);
                }

                return;
            }

            switch (opCodeId.Protocol)
            {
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
        finally
        {
            packStream.Return();
        }
    }
}
