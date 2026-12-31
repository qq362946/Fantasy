using System.Collections.Generic;
using Fantasy.Exceptions;
using Fantasy.Stream;
using Fantasy.Tasks;

namespace Fantasy.Network.Message
{
    internal sealed class ClientMessageScheduler
    {
        private readonly Session _session;
        private readonly MessageDispatcher _messageDispatcher;
    
        private readonly Dictionary<long, FTask<IResponse>> _callback;
        
        public ClientMessageScheduler(Session session)
        {
            _messageDispatcher = session.MessageDispatcher;
        
            _session = session;
            _callback = session.Callback;
        }
    
        public void Scheduler(NetworkPackStream packStream)
        {
            switch (packStream.OpCodeIdStruct.Protocol)
            {
                case OpCodeType.OuterPingResponse:
                {
                    var pingId = packStream.RpcId;
                    packStream.Return();
                    _session.OnPingResponse(pingId);
                    return;
                }
                case OpCodeType.OuterHandshakeResponse:
                {
                    // 握手响应只有包头，服务器的协议版本放在 RpcId 的位置上。
                    var serverVersion = packStream.RpcId;
                    packStream.Return();
                    _session.OnHandshakeResponse(serverVersion);
                    return;
                }
                case OpCodeType.OuterMessage:
                case OpCodeType.OuterRoamingMessage:
                {
                    try
                    {
                        _messageDispatcher.MessageHandler(_session, packStream);
                        return;
                    }
                    finally
                    {
                        packStream.Return();
                    }
                }
                case OpCodeType.OuterResponse:
                case OpCodeType.OuterRoamingResponse:
                {
                    try
                    {
                        if (!_messageDispatcher.TryDeserializeResponse(packStream, out var aResponse))
                        {
                            return;
                        }

                        _session.RaiseMessageReceived(aResponse);

                        if (!_callback.Remove(packStream.RpcId, out var callback))
                        {
                            throw new MessageSchedulerException($"RPC callback not found (RpcId: {packStream.RpcId}, ProtocolCode: {packStream.ProtocolCode}).");
                        }

                        try
                        {
                            callback.SetResult(aResponse);
                        }
                        catch (System.Exception e)
                        {
                            // 这是业务层 await Call 之后的代码抛出的异常（FTask.Coroutine 会重抛），不是收包出错：
                            // 只记日志，不能让它走到 Session.OnReceive 的兜底把连接断开。
                            Log.Error(e);
                        }

                        return;
                    }
                    finally
                    {
                        packStream.Return();
                    }
                }
                default:
                {
                    throw new MessageSchedulerException(
                        $"Unsupported outer protocol type {packStream.OpCodeIdStruct.Protocol} (ProtocolCode: {packStream.ProtocolCode}).");
                }
            }
        }
    }
}
