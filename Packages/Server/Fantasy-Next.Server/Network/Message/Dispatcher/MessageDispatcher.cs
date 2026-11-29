using Fantasy.Assembly;
using Fantasy.DataStructure.Dictionary;
using Fantasy.Stream;
using Fantasy.Tasks;

namespace Fantasy.Network;

public sealed class MessageDispatcher : IAssemblyLifecycle
{
    private Scene _scene;
    
    private UInt32FrozenDictionary<Type> _opCodeDictionary;
    private UInt32FrozenDictionary<Func<NetworkPackStream, IPeerResponse>> _peerResponseDeserializeDictionary;
    private UInt32FrozenDictionary<(Type Type, Func<IResponse> Create)> _responses;
    private UInt32FrozenDictionary<Func<Session, uint, NetworkPackStream, FTask>> _messageHandlerDictionary;
    private UInt32FrozenDictionary<Func<Session, IEntity, uint, NetworkPackStream, FTask>> _peerMessageHandlerDictionary;
    private UInt32FrozenDictionary<int> _roamingTypeDictionary;

    private readonly UInt32MergerFrozenDictionary<Type> _opCodeMerger = new();
    private readonly UInt32MergerFrozenDictionary<Func<NetworkPackStream, IPeerResponse>> _peerResponseDeserializeMerger = new();
    private readonly UInt32MergerFrozenDictionary<(Type Type, Func<IResponse> Create)> _responseMerger = new();
    private readonly UInt32MergerFrozenDictionary<Func<Session, uint, NetworkPackStream, FTask>> _messageHandlerMerger = new();
    private readonly UInt32MergerFrozenDictionary<Func<Session, IEntity, uint, NetworkPackStream, FTask>> _peerMessageHandlerMerger = new();
    private readonly UInt32MergerFrozenDictionary<int> _roamingTypeMerger = new();

    #region AssemblyManifest

    public MessageDispatcher()
    {
        _opCodeDictionary = _opCodeMerger.GetFrozenDictionary();
        _peerResponseDeserializeDictionary = _peerResponseDeserializeMerger.GetFrozenDictionary();
        _responses = _responseMerger.GetFrozenDictionary();
        _messageHandlerDictionary = _messageHandlerMerger.GetFrozenDictionary();
        _peerMessageHandlerDictionary = _peerMessageHandlerMerger.GetFrozenDictionary();
        _roamingTypeDictionary = _roamingTypeMerger.GetFrozenDictionary();
    }

    /// <summary>
    /// 初始化消息分发器并注册到程序集生命周期管理。
    /// </summary>
    /// <returns>初始化后的消息分发器实例</returns>
    internal async FTask<MessageDispatcher> Initialize(Scene scene)
    {
        _scene = scene;
        await AssemblyLifecycle.Add(this);
        return this;
    }
    
    public Task OnLoad(AssemblyManifest assemblyManifest)
    {
        var assemblyManifestId = assemblyManifest.AssemblyManifestId;

        return AssemblyLifecycle.RunOnContext(_scene.Context, () =>
        {
            var opCodeSourceGenerator = assemblyManifest.GetSourceGenerator<IOpCodeRegistrar>("OpCodeRegistrar");
            var opCodeIndices = opCodeSourceGenerator.GetSceneIndices(_scene.SceneType);

            if (opCodeIndices.Length > 0)
            {
                var typeOpCodes = opCodeSourceGenerator.TypeOpCodes();
                var opCodeTypes = opCodeSourceGenerator.OpCodeTypes();
                var peerResponseDeserializes = opCodeSourceGenerator.PeerResponseDeserializes();
                var peerResponseOpCodeList = new List<uint>();
                var peerResponseDeserializeList = new List<Func<NetworkPackStream, IPeerResponse>>();
                var typeOpCodeArray = new uint[opCodeIndices.Length];
                var opCodeTypeArray = new Type[opCodeIndices.Length];

                var index = 0;
                foreach (var opCodeIndex in opCodeIndices)
                {
                    typeOpCodeArray[index] = typeOpCodes[opCodeIndex];
                    opCodeTypeArray[index] = opCodeTypes[opCodeIndex];
                    index++;

                    // 内网响应和 OpCode 表用同一份按 Scene 筛过的下标。
                    if (peerResponseDeserializes[opCodeIndex] != null)
                    {
                        peerResponseOpCodeList.Add(typeOpCodes[opCodeIndex]);
                        peerResponseDeserializeList.Add(peerResponseDeserializes[opCodeIndex]);
                    }
                }

                _opCodeMerger.Add(assemblyManifestId, typeOpCodeArray, opCodeTypeArray);
                _peerResponseDeserializeMerger.Add(assemblyManifestId, peerResponseOpCodeList.ToArray(), peerResponseDeserializeList.ToArray());
            }
            else
            {
                _opCodeMerger.Remove(assemblyManifestId);
                _peerResponseDeserializeMerger.Remove(assemblyManifestId);
            }

            _opCodeDictionary = _opCodeMerger.GetFrozenDictionary();
            _peerResponseDeserializeDictionary = _peerResponseDeserializeMerger.GetFrozenDictionary();
            
            // 漫游协议的 OpCode -> RoamingType 不按 Scene 过滤：
            // 协议上标注的 Scene 是处理它的目标 Scene，而负责路由的 Gate 和发起方同样需要这张表。
            var roamingTypeOpCodes = opCodeSourceGenerator.RoamingTypeOpCodes();

            if (roamingTypeOpCodes.Length > 0)
            {
                _roamingTypeMerger.Add(assemblyManifestId, roamingTypeOpCodes, opCodeSourceGenerator.RoamingTypes());
            }
            else
            {
                _roamingTypeMerger.Remove(assemblyManifestId);
            }

            _roamingTypeDictionary = _roamingTypeMerger.GetFrozenDictionary();

            var responseTypeSourceGenerator = assemblyManifest.GetSourceGenerator<IResponseTypeRegistrar>("ResponseTypeRegistrar");
            var responseOpCodes = responseTypeSourceGenerator.OpCodes();
            var responseTypes = responseTypeSourceGenerator.Types();
            var responseFactories = responseTypeSourceGenerator.ResponseFactories();
            // 本 Scene 的请求，加上所有 Scene 的漫游请求：路由不可用时，Gate 要替目标端给客户端回错误响应。
            var responseTypeIndices = new SortedSet<int>(responseTypeSourceGenerator.GetSceneIndices(_scene.SceneType));

            for (var i = 0; i < responseOpCodes.Length; i++)
            {
                if (Array.IndexOf(roamingTypeOpCodes, responseOpCodes[i]) >= 0)
                {
                    responseTypeIndices.Add(i);
                }
            }

            if (responseTypeIndices.Count > 0)
            {
                var opCodeArray = new uint[responseTypeIndices.Count];
                var responses = new (Type Type, Func<IResponse> Create)[responseTypeIndices.Count];

                var index = 0;
                foreach (var responseTypeIndex in responseTypeIndices)
                {
                    opCodeArray[index] = responseOpCodes[responseTypeIndex];
                    responses[index] = (responseTypes[responseTypeIndex], responseFactories[responseTypeIndex]);
                    index++;
                }

                _responseMerger.Add(assemblyManifestId, opCodeArray, responses);
            }
            else
            {
                _responseMerger.Remove(assemblyManifestId);
            }

            _responses = _responseMerger.GetFrozenDictionary();

            var messageHandlerSourceGenerator = assemblyManifest.GetSourceGenerator<IMessageHandlerRegistrar>("MessageHandlerRegistrar");
            var messageHandlerIndices = messageHandlerSourceGenerator.GetSceneIndices(_scene.SceneType);

            if (messageHandlerIndices.Length > 0)
            {
                var messageHandlerOpCodes = messageHandlerSourceGenerator.MessageHandlerOpCodes();
                var messageHandlers = messageHandlerSourceGenerator.MessageHandlers();
                var messageHandlerOpCodeArray = new uint[messageHandlerIndices.Length];
                var messageHandlerArray = new Func<Session, uint, NetworkPackStream, FTask>[messageHandlerIndices.Length];

                var index = 0;
                foreach (var messageHandlerIndex in messageHandlerIndices)
                {
                    messageHandlerOpCodeArray[index] = messageHandlerOpCodes[messageHandlerIndex];
                    messageHandlerArray[index] = messageHandlers[messageHandlerIndex];
                    index++;
                }

                _messageHandlerMerger.Add(assemblyManifestId, messageHandlerOpCodeArray, messageHandlerArray);
            }
            else
            {
                _messageHandlerMerger.Remove(assemblyManifestId);
            }

            _messageHandlerDictionary = _messageHandlerMerger.GetFrozenDictionary();

            var peerMessageHandlerIndices = messageHandlerSourceGenerator.GetPeerSceneIndices(_scene.SceneType);

            if (peerMessageHandlerIndices.Length > 0)
            {
                var peerMessageHandlerOpCodes = messageHandlerSourceGenerator.PeerMessageHandlerOpCodes();
                var peesMessageHandlers = messageHandlerSourceGenerator.PeesMessageHandler();
                var peerMessageHandlerOpCodeArray = new uint[peerMessageHandlerIndices.Length];
                var peesMessageHandlerArray = new Func<Session, IEntity, uint, NetworkPackStream, FTask>[peerMessageHandlerIndices.Length];

                var index = 0;
                foreach (var peerMessageHandlerIndex in peerMessageHandlerIndices)
                {
                    peerMessageHandlerOpCodeArray[index] = peerMessageHandlerOpCodes[peerMessageHandlerIndex];
                    peesMessageHandlerArray[index] = peesMessageHandlers[peerMessageHandlerIndex];
                    index++;
                }

                _peerMessageHandlerMerger.Add(assemblyManifestId, peerMessageHandlerOpCodeArray, peesMessageHandlerArray);
            }
            else
            {
                _peerMessageHandlerMerger.Remove(assemblyManifestId);
            }
            
            _peerMessageHandlerDictionary = _peerMessageHandlerMerger.GetFrozenDictionary();
        });
    }

    public Task OnUnload(AssemblyManifest assemblyManifest)
    {
        var assemblyManifestId = assemblyManifest.AssemblyManifestId;
        
        return AssemblyLifecycle.RunOnContext(_scene.Context, () =>
        {
            if (_opCodeMerger.Remove(assemblyManifestId))
            {
                _opCodeDictionary = _opCodeMerger.GetFrozenDictionary();
            }

            if (_peerResponseDeserializeMerger.Remove(assemblyManifestId))
            {
                _peerResponseDeserializeDictionary = _peerResponseDeserializeMerger.GetFrozenDictionary();
            }

            if (_roamingTypeMerger.Remove(assemblyManifestId))
            {
                _roamingTypeDictionary = _roamingTypeMerger.GetFrozenDictionary();
            }

            if (_responseMerger.Remove(assemblyManifestId))
            {
                _responses = _responseMerger.GetFrozenDictionary();
            }
            
            if (_messageHandlerMerger.Remove(assemblyManifestId))
            {
                _messageHandlerDictionary = _messageHandlerMerger.GetFrozenDictionary();
            }

            if (_peerMessageHandlerMerger.Remove(assemblyManifestId))
            {
                _peerMessageHandlerDictionary = _peerMessageHandlerMerger.GetFrozenDictionary();
            }
        });
    }
    
    internal void Close()
    {
        AssemblyLifecycle.Remove(this);
    }

    #endregion
    
    internal bool TryGetOpCodeType(uint opCode, out Type type)
    {
        return _opCodeDictionary.TryGetValue(opCode, out type);
    }

    /// <summary>
    /// 按协议号把收到的内网响应反序列化出来。本 Scene 不认识这个协议号时返回 false。
    /// </summary>
    internal bool TryDeserializePeerResponse(NetworkPackStream packStream, out IPeerResponse response)
    {
        if (_peerResponseDeserializeDictionary.TryGetValue(packStream.ProtocolCode, out var deserialize))
        {
            response = deserialize(packStream);
            return true;
        }

        response = null;
        return false;
    }

    internal bool TryGetRoamingType(uint opCode, out int roamingType)
    {
        return _roamingTypeDictionary.TryGetValue(opCode, out roamingType);
    }

    /// <summary>
    /// 把收到的外网消息交给处理器。处理器委托自己完成反序列化，所以正常情况下只查这一次表。
    /// </summary>
    internal void MessageHandler(Session session, NetworkPackStream packStream)
    {
        var protocolCode = packStream.ProtocolCode;

        if (_messageHandlerDictionary.TryGetValue(protocolCode, out var handler))
        {
            handler(session, packStream.RpcId, packStream).Coroutine();
            return;
        }

        // 没有处理器时才查类型：不认识的协议直接忽略，认识但本 Scene 没人处理的抛异常。
        if (_opCodeDictionary.TryGetValue(protocolCode, out var type))
        {
            throw UnhandledMessage(session, type);
        }
    }

    /// <summary>
    /// 按协议号取 Peer 消息的处理器。处理器委托自己完成反序列化。
    /// </summary>
    internal bool TryGetPeerMessageHandler(uint opCode, out Func<Session, IEntity, uint, NetworkPackStream, FTask> handler)
    {
        return _peerMessageHandlerDictionary.TryGetValue(opCode, out handler);
    }

    internal InvalidOperationException UnhandledMessage(Session session, Type type)
    {
        return new InvalidOperationException($"Scene:{session.Scene.SceneConfigId} SceneType:{session.Scene.SceneType} Found Unhandled Message: {type.FullName}");
    }

    /// <summary>
    /// 给一个漫游请求回错误响应。本 Scene 没有登记这个请求的响应类型时什么都不发，由请求方自己超时。
    /// </summary>
    internal void SendFailRoamingResponse(Session session, uint requestOpCode, uint error, uint rpcId)
    {
        if (rpcId == 0 || session == null || session.IsDisposed || !TryGetRoamingResponse(requestOpCode, out var response))
        {
            return;
        }

        var failResponse = (IPeerResponse)response.Create();
        failResponse.ErrorCode = error;
        session.Send(failResponse, response.Type, 0, rpcId);
    }

    /// <summary>
    /// 为一个漫游请求创建带错误码的响应；没有登记响应类型时退回到通用的 <see cref="PeerResponse"/>。
    /// </summary>
    internal IPeerResponse CreateFailRoamingResponse(uint requestOpCode, uint error)
    {
        var failResponse = TryGetRoamingResponse(requestOpCode, out var response) ? (IPeerResponse)response.Create() : PeerResponse.Create();
        failResponse.ErrorCode = error;
        return failResponse;
    }

    private bool TryGetRoamingResponse(uint requestOpCode, out (Type Type, Func<IResponse> Create) response)
    {
        response = default;
        return _responses != null && _responses.TryGetValue(requestOpCode, out response);
    }

    internal void SendFailPeerResponse(Session session, uint requestOpCode, uint error, uint rpcId)
    {
        Type responseType;
        IPeerResponse findResponse;
        if (_responses.TryGetValue(requestOpCode, out var response))
        {
            responseType = response.Type;
            findResponse = (IPeerResponse)response.Create();
        }
        else
        {
            responseType = typeof(PeerResponse);
            findResponse = new PeerResponse();
        }
        
        findResponse.ErrorCode = error;
        session.Send(findResponse, responseType, 0, rpcId);
    }
}