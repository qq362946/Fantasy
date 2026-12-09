using System;
using System.IO;
using System.Threading.Tasks;
using System.Buffers;
using Fantasy.Assembly;
using Fantasy.DataStructure.Dictionary;
using Fantasy.Network;
using Fantasy.Stream;
using Fantasy.Tasks;
using LightProto;

namespace Fantasy.Serialize
{
    /// <summary>
    /// Unity（Mono / IL2CPP）不支持接口静态抽象成员，不能写 T.ProtoReader。
    /// 每个消息类型第一次用到时通过 LightProto 查一次生成的 ProtoReader / ProtoWriter，之后直接读静态字段。
    /// </summary>
    internal static class ProtoParserCache<T>
    {
        public static readonly IProtoReader<T> Reader = Serializer.GetProtoReader<T>();
        public static readonly IProtoWriter<T> Writer = Serializer.GetProtoWriter<T>();
    }

    public sealed class ProtoBufSerialize : IAssemblyLifecycle
    {
        private Session _session;
    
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
        internal async FTask<ProtoBufSerialize> Initialize(Session session)
        {
            _session = session;
            // 先用空表，没有任何程序集注册时查表也不会是 null。
            _deserializes = _deserializeMerger.GetFrozenDictionary();
            _serializes = _serializeMerger.GetFrozenDictionary();
            await AssemblyLifecycle.Add(this);
            return this;
        }
    
        public Task OnLoad(AssemblyManifest assemblyManifest)
        {
            var assemblyManifestId = assemblyManifest.AssemblyManifestId;
        
            return AssemblyLifecycle.Run(() =>
            {
                var sourceGenerator = assemblyManifest.GetSourceGenerator<IProtoBufSerializeRegistrar>("ProtoBuf");
            
                var typeHandles = sourceGenerator.TypeHandles();
                var serializeDelegates = sourceGenerator.SerializeDelegates();
                var deserializeDelegates = sourceGenerator.DeserializeDelegates();
            
                if (typeHandles.Length > 0)
                {
                    _deserializeMerger.Add(assemblyManifestId, typeHandles, deserializeDelegates);
                    _serializeMerger.Add(assemblyManifestId, typeHandles, serializeDelegates);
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
        
            return AssemblyLifecycle.Run(() =>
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

        #endregion

        #region Deserialize

        public T Deserialize<T>(byte[] bytes) where T : IProtoParser<T>
        {
            return Serializer.Deserialize<T>(new ReadOnlySpan<byte>(bytes), ProtoParserCache<T>.Reader);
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
            return DeserializeFromStream(stream, ProtoParserCache<T>.Reader);
        }

        /// <summary>
        /// 同上，显式传入 ProtoReader。Unity 下源代码生成器生成的委托调用这个重载（不支持 T.ProtoReader）。
        /// </summary>
        public static T DeserializeFromStream<T>(System.IO.Stream stream, IProtoReader<T> reader)
        {
            if (stream is MemoryStream memoryStream && memoryStream.TryGetBuffer(out var buffer))
            {
                // buffer 覆盖的是流的 [0, Length)，Position 是相对它起点的偏移。
                var position = (int)memoryStream.Position;
                var body = buffer.AsSpan(position, buffer.Count - position);
                memoryStream.Position = memoryStream.Length;
                return Serializer.Deserialize<T>(body, reader);
            }

            return Serializer.Deserialize<T>(stream, reader);
        }

        public object Deserialize(Type type, byte[] bytes)
        {
            // publiclyVisible: true 让 DeserializeFromStream 能直接在这个数组上解析。
            return GetDeserializer(type)(new MemoryStream(bytes, 0, bytes.Length, writable: false, publiclyVisible: true));
        }
    
        public IMessage Deserialize(Type type, NetworkPackStream packStream)
        {
            return GetDeserializer(type)(packStream);
        }
    
        public T Deserialize<T>(byte[] bytes, int index, int count) where T : IProtoParser<T>
        {
            return Serializer.Deserialize<T>(new ReadOnlySpan<byte>(bytes, index, count), ProtoParserCache<T>.Reader);
        }
    
        public object Deserialize(Type type, byte[] bytes, int index, int count)
        {
            using var stream = new MemoryStream(bytes, index, count, writable: false, publiclyVisible: true);
            return GetDeserializer(type)(stream);
        }

        #endregion

        #region Serialize

        private Action<IBufferWriter<byte>, IMessage> GetSerializer(Type type)
        {
            return _serializes.TryGetValue(type.TypeHandle, out var serialize) ? serialize : throw NotRegistered(type);
        }

        private Func<System.IO.Stream, IMessage> GetDeserializer(Type type)
        {
            return _deserializes.TryGetValue(type.TypeHandle, out var deserialize) ? deserialize : throw NotRegistered(type);
        }

        /// <summary>
        /// 协议所在的程序集没有注册到框架时，告诉开发者是哪个协议、哪个程序集、该怎么做。
        /// </summary>
        internal static InvalidOperationException NotRegistered(Type type)
        {
            var assembly = type.Assembly.GetName().Name;
            return new InvalidOperationException(
                $"协议 {type.FullName} 没有注册：它所在的程序集 {assembly} 还没有注册到框架。" +
                $"请在 Unity 菜单 Fantasy → 程序集注册 里注册 {assembly}，或在连接前调用它生成的 XXX_AssemblyInitializer.Initialize()。" +
                $"如果 {assembly} 不在列表里，检查它是否引用了 Fantasy-Next.Unity 并定义了 FANTASY。");
        }

        public byte[] Serialize(Type type, IMessage obj)
        {
            _cachedStream.SetLength(0);
            _cachedStream.Position = 0;
            GetSerializer(type)(_cachedStream, obj);
            return _cachedStream.ToArray();
        }
    
        public byte[] Serialize<T>(T @object) where T : IProtoParser<T>
        {
            return @object.ToByteArray(ProtoParserCache<T>.Writer);
        }
    
        public void Serialize<T>(T @object, IBufferWriter<byte> buffer) where T : IProtoParser<T>
        {
            Serializer.Serialize<T>(buffer, @object, ProtoParserCache<T>.Writer);
        }
    
        public void Serialize(Type type, IMessage @object, IBufferWriter<byte> buffer)
        {
            GetSerializer(type)(buffer, @object);
        }

        #endregion

        #region Clone

        public T Clone<T>(T t) where T : IProtoParser<T>
        {
            return CloneMessage(t);
        }

        public static T CloneMessage<T>(T message) where T : IProtoParser<T>
        {
            return Serializer.DeepClone(message, ProtoParserCache<T>.Reader, ProtoParserCache<T>.Writer);
        }
    
        public object Clone(Type type, IMessage @object)
        {
            _cachedStream.SetLength(0);
            _cachedStream.Position = 0;
        
            GetSerializer(type)(_cachedStream, @object);
            _cachedStream.Position = 0;
            return GetDeserializer(type)(_cachedStream);
        }

        #endregion
    }
}
