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
                    
                    if (callerContext == null)
                    {
                        // 调用方没有同步上下文（Task.Run、普通的 async Main）：不能在这里直接完成，
                        // 否则它 await 之后的代码会留在 Session 上下文上，连接一断开，它后面的 await 就再也回不来。
                        // 和 .NET 的规则一样，放到线程池上继续。
                        ThreadPool.UnsafeQueueUserWorkItem(static s =>
                        {
                            try
                            {
                                s.Task.SetResult(s.Response);
                            }
                            catch (Exception e)
                            {
                                Log.Error(e);
                            }
                        }, (Task: callbackTask, Response: aResponse), false);
                    }
                    else if (ReferenceEquals(callerContext, CallerContext.Current))
                    {
                        try
                        {
                            callbackTask.SetResult(aResponse);
                        }
                        catch (Exception e)
                        {
                            // 这是业务层 await Call 之后的代码抛出的异常（FTask.Coroutine 会重抛），不是收包出错：
                            // 只记日志，不能让它走到 Session.OnReceive 的兜底把连接断开。
                            Log.Error(e);
                        }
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