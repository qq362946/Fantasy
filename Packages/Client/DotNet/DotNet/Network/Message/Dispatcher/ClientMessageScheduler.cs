using System.Runtime.CompilerServices;
using Fantasy.Exceptions;
using Fantasy.Stream;
using Fantasy.Tasks;
using CallerContext = System.Threading.SynchronizationContext;

namespace Fantasy.Network.Message;

internal sealed class ClientMessageScheduler
{
    private readonly Session _session;
    private readonly MessageDispatcher _messageDispatcher;
    
    private readonly Dictionary<long, (FTask<IResponse> Task, CallerContext Context)> _callback;
    
    public ClientMessageScheduler() { }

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
                packStream.Return();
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

                    var callbackTask = callback.Task;
                    var callerContext = callback.Context;
                    
                    if (callerContext == null || ReferenceEquals(callerContext, CallerContext.Current))
                    {
                        callbackTask.SetResult(aResponse);
                    }
                    else
                    {
                        callerContext.PostPooled(
                            static s => s.Task.SetResult(s.Response),
                            (Task: callbackTask, Response: aResponse));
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