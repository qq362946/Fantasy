using Fantasy.Assembly;
using Fantasy.DataStructure.Dictionary;
using Fantasy.Stream;
using Fantasy.Tasks;

namespace Fantasy.Network;

public sealed class MessageDispatcher : IAssemblyLifecycle
{
    private SynchronizationContext _context;
    
    private sealed record DispatchTables(
        UInt32FrozenDictionary<Type> OpCodes,
        UInt32FrozenDictionary<Func<NetworkPackStream, IResponse>> Responses,
        UInt32FrozenDictionary<Func<Session, uint, NetworkPackStream, FTask>> Handlers);

    private volatile DispatchTables _tables;

    private readonly UInt32MergerFrozenDictionary<Type> _opCodeMerger = new();
    private readonly UInt32MergerFrozenDictionary<Func<NetworkPackStream, IResponse>> _responseDeserializeMerger = new();
    private readonly UInt32MergerFrozenDictionary<Func<Session, uint, NetworkPackStream, FTask>> _messageHandlerMerger = new();

    public MessageDispatcher() => Publish();

    private void Publish() => _tables = new(
        _opCodeMerger.GetFrozenDictionary(), _responseDeserializeMerger.GetFrozenDictionary(),
        _messageHandlerMerger.GetFrozenDictionary());

    #region AssemblyManifest

    /// <summary>
    /// 初始化消息分发器并注册到程序集生命周期管理。
    /// </summary>
    /// <returns>初始化后的消息分发器实例</returns>
    internal Task Initialize(SynchronizationContext context)
    {
        _context = context;
        return AssemblyLifecycle.Add(this);
    }
    
    public Task OnLoad(AssemblyManifest assemblyManifest)
    {
        var assemblyManifestId = assemblyManifest.AssemblyManifestId;

        return AssemblyLifecycle.RunOnContext(_context, () =>
        {
            var opCodeSourceGenerator = assemblyManifest.GetSourceGenerator<IOpCodeRegistrar>("OpCodeRegistrar");
            
            var typeOpCodes = opCodeSourceGenerator.TypeOpCodes();
            var opCodeTypes = opCodeSourceGenerator.OpCodeTypes();

            if (opCodeTypes.Length > 0)
            {
                _opCodeMerger.Add(assemblyManifestId, typeOpCodes, opCodeTypes);
            }
            else
            {
                _opCodeMerger.Remove(assemblyManifestId);
            }

            var responseDeserializes = opCodeSourceGenerator.ResponseDeserializes();
            var responseOpCodeList = new List<uint>();
            var responseDeserializeList = new List<Func<NetworkPackStream, IResponse>>();

            for (var i = 0; i < responseDeserializes.Length; i++)
            {
                if (responseDeserializes[i] != null)
                {
                    responseOpCodeList.Add(typeOpCodes[i]);
                    responseDeserializeList.Add(responseDeserializes[i]);
                }
            }

            if (responseOpCodeList.Count > 0)
            {
                _responseDeserializeMerger.Add(assemblyManifestId, responseOpCodeList.ToArray(), responseDeserializeList.ToArray());
            }
            else
            {
                _responseDeserializeMerger.Remove(assemblyManifestId);
            }

            var messageHandlerSourceGenerator = assemblyManifest.GetSourceGenerator<IMessageHandlerRegistrar>("MessageHandlerRegistrar");
            
            var messageHandlerOpCodes = messageHandlerSourceGenerator.MessageHandlerOpCodes();
            var messageHandlers = messageHandlerSourceGenerator.MessageHandlers();
            
            if (messageHandlerOpCodes.Length > 0)
            {
                _messageHandlerMerger.Add(assemblyManifestId, messageHandlerOpCodes, messageHandlers);
            }
            else
            {
                _messageHandlerMerger.Remove(assemblyManifestId);
            }

            Publish();
        });
    }

    public Task OnUnload(AssemblyManifest assemblyManifest)
    {
        var assemblyManifestId = assemblyManifest.AssemblyManifestId;
        
        return AssemblyLifecycle.RunOnContext(_context, () =>
        {
            _opCodeMerger.Remove(assemblyManifestId);
            _responseDeserializeMerger.Remove(assemblyManifestId);
            _messageHandlerMerger.Remove(assemblyManifestId);
            Publish();
        });
    }

    #endregion
    
    /// <summary>
    /// 按协议号把收到的响应反序列化出来。不认识这个协议号时返回 false。
    /// </summary>
    internal bool TryDeserializeResponse(NetworkPackStream packStream, out IResponse response)
    {
        if (_tables.Responses.TryGetValue(packStream.ProtocolCode, out var deserialize))
        {
            response = deserialize(packStream);
            return true;
        }

        response = null;
        return false;
    }

    /// <summary>
    /// 把收到的消息交给处理器。处理器委托自己完成反序列化，所以有处理器时只查这一次表。
    /// </summary>
    internal void MessageHandler(Session session, NetworkPackStream packStream)
    {
        var protocolCode = packStream.ProtocolCode;

        var tables = _tables;
        // 有处理器时，Message<T>.Handle 跑完后会用同一份消息通知 Session.On 的监听者，这里不用再管。
        if (tables.Handlers.TryGetValue(protocolCode, out var handler))
        {
            handler(session, packStream.RpcId, packStream).Coroutine();
            return;
        }

        if (session.MessageListener.TryNotify(protocolCode, packStream))
        {
            return;
        }

        // 没人处理时才查类型：不认识的协议直接忽略，认识的打警告。
        if (tables.OpCodes.TryGetValue(protocolCode, out var type))
        {
            Log.Warning($"Found Unhandled Message: {type.FullName}，既没有 Message<T> 处理器，也没有 Session.On 监听。");
        }
    }
}