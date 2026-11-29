using System.Buffers;
using Fantasy.Assembly;
using Fantasy.DataStructure.Dictionary;
using Fantasy.Network;
using Fantasy.Stream;
using Fantasy.Tasks;
using LightProto;

namespace Fantasy.Serialize;

public sealed class ProtoBufSerialize : IAssemblyLifecycle
{
    private Scene _scene;
    
    private readonly NetworkPackStream _cachedStream = new NetworkPackStream(NetworkStreamSource.Serializer);

    private RuntimeTypeHandleFrozenDictionary<Func<System.IO.Stream, IMessage>> _deserializes;
    private RuntimeTypeHandleFrozenDictionary<Action<IBufferWriter<byte>, IMessage>> _serializes;
    
    private readonly TypeHandleMergerFrozenDictionary<Func<System.IO.Stream, IMessage>> _deserializeMerger = new();
    private readonly TypeHandleMergerFrozenDictionary<Action<IBufferWriter<byte>, IMessage>> _serializeMerger = new();

    #region AssemblyManifest

    /// <summary>
    /// 初始化 ProtoBuf 序列化器并注册到程序集生命周期管理。
    /// </summary>
    /// <returns>初始化后的 ProtoBufPack 实例</returns>
    internal async FTask<ProtoBufSerialize> Initialize(Scene scene)
    {
        _scene = scene;
        // 先用空表，没有任何程序集注册时查表也不会是 null。
        _deserializes = _deserializeMerger.GetFrozenDictionary();
        _serializes = _serializeMerger.GetFrozenDictionary();
        await AssemblyLifecycle.Add(this);
        return this;
    }
    
    public Task OnLoad(AssemblyManifest assemblyManifest)
    {
        var assemblyManifestId = assemblyManifest.AssemblyManifestId;
        
        return AssemblyLifecycle.RunOnContext(_scene.Context, () =>
        {
            var sourceGenerator = assemblyManifest.GetSourceGenerator<IProtoBufSerializeRegistrar>("ProtoBuf");
            var indices = sourceGenerator.GetSceneIndices(_scene.SceneType);

            if (indices.Length > 0)
            {
                var typeHandles = sourceGenerator.TypeHandles();
                var serializeDelegates = sourceGenerator.SerializeDelegates();
                var deserializeDelegates = sourceGenerator.DeserializeDelegates();
                var runtimeTypeHandles = new RuntimeTypeHandle[indices.Length];
                var serializes = new Action<IBufferWriter<byte>, IMessage>[indices.Length];
                var deserializes = new Func<System.IO.Stream, IMessage>[indices.Length];
                
                for (var i = 0; i < indices.Length; i++)
                {
                    var index = indices[i];
                    runtimeTypeHandles[i] = typeHandles[index];
                    serializes[i] = serializeDelegates[index];
                    deserializes[i] = deserializeDelegates[index];
                }

                _deserializeMerger.Add(assemblyManifestId, runtimeTypeHandles, deserializes);
                _serializeMerger.Add(assemblyManifestId, runtimeTypeHandles, serializes);
            }
            else
            {
                _deserializeMerger.Remove(assemblyManifestId);
                _serializeMerger.Remove(assemblyManifestId);
            }

            _deserializes = _deserializeMerger.GetFrozenDictionary();
            _serializes = _serializeMerger.GetFrozenDictionary();
        });
    }

    public Task OnUnload(AssemblyManifest assemblyManifest)
    {
        var assemblyManifestId = assemblyManifest.AssemblyManifestId;
        
        return AssemblyLifecycle.RunOnContext(_scene.Context, () =>
        {
            if (_deserializeMerger.Remove(assemblyManifestId))
            {
                _deserializes = _deserializeMerger.GetFrozenDictionary();
            }

            if (_serializeMerger.Remove(assemblyManifestId))
            {
                _serializes = _serializeMerger.GetFrozenDictionary();
            }
        });
    }
    
    internal void Close()
    {
        AssemblyLifecycle.Remove(this);
    }

    #endregion

    #region Deserialize

    public T Deserialize<T>(byte[] bytes) where T : IProtoParser<T>
    {
        return Serializer.Deserialize<T>(new ReadOnlySpan<byte>(bytes), T.ProtoReader);
    }

    public T Deserialize<T>(NetworkPackStream packStream) where T : IProtoParser<T>
    {
        return DeserializeFromStream<T>(packStream);
    }

    /// <summary>
    /// 从流的当前位置读到末尾，反序列化出一条消息。源代码生成器生成的反序列化委托调用的就是这个方法。
    /// </summary>
    /// <remarks>
    /// LightProto 的流式反序列化每次都要新建一个带 4KB 缓冲区的读取器，再把数据从流里拷进去。
    /// 而网络收到的消息本来就完整地放在 MemoryStream（NetworkPackStream）的数组里，
    /// 所以这里直接在那段数组上解析：不新建读取器，不拷贝。只有拿不到底层数组的流才走原来的流式路径。
    /// 两条路径结束后，流的位置都在末尾。
    /// </remarks>
    public static T DeserializeFromStream<T>(System.IO.Stream stream) where T : IProtoParser<T>
    {
        if (stream is MemoryStream memoryStream && memoryStream.TryGetBuffer(out var buffer))
        {
            // buffer 覆盖的是流的 [0, Length)，Position 是相对它起点的偏移。
            var position = (int)memoryStream.Position;
            var body = buffer.AsSpan(position, buffer.Count - position);
            memoryStream.Position = memoryStream.Length;
            return Serializer.Deserialize<T>(body, T.ProtoReader);
        }

        return Serializer.Deserialize<T>(stream, T.ProtoReader);
    }

    public object Deserialize(Type type, byte[] bytes)
    {
        // publiclyVisible: true 让 DeserializeFromStream 能直接在这个数组上解析。
        return _deserializes[type.TypeHandle](new MemoryStream(bytes, 0, bytes.Length, writable: false, publiclyVisible: true));
    }
    
    public IMessage Deserialize(Type type, NetworkPackStream packStream)
    {
        return _deserializes[type.TypeHandle](packStream);
    }
    
    public T Deserialize<T>(byte[] bytes, int index, int count) where T : IProtoParser<T>
    {
        return Serializer.Deserialize<T>(new ReadOnlySpan<byte>(bytes, index, count), T.ProtoReader);
    }
    
    public object Deserialize(Type type, byte[] bytes, int index, int count)
    {
        using var stream = new MemoryStream(bytes, index, count, writable: false, publiclyVisible: true);
        return _deserializes[type.TypeHandle](stream);
    }

    #endregion

    #region Serialize

    public byte[] Serialize(Type type, IMessage obj)
    {
        _cachedStream.SetLength(0);
        _cachedStream.Position = 0;
        _serializes[type.TypeHandle](_cachedStream, obj);
        return _cachedStream.ToArray();
    }
    
    public byte[] Serialize<T>(T @object) where T : IProtoParser<T>
    {
        return @object.ToByteArray();
    }
    
    public void Serialize<T>(T @object, IBufferWriter<byte> buffer) where T : IProtoParser<T>
    {
        Serializer.Serialize<T>(buffer, @object, T.ProtoWriter);
    }
    
    public void Serialize(Type type, IMessage @object, IBufferWriter<byte> buffer)
    {
        _serializes[type.TypeHandle](buffer, @object);
    }

    #endregion

    #region Clone

    public T Clone<T>(T t) where T : IProtoParser<T>
    {
        return Deserialize<T>(Serialize(t));
    }
    
    public object Clone(Type type, IMessage @object)
    {
        _cachedStream.SetLength(0);
        _cachedStream.Position = 0;
        
        _serializes[type.TypeHandle](_cachedStream, @object);
        _cachedStream.Position = 0;
        return _deserializes[type.TypeHandle](_cachedStream);
    }

    #endregion
}
