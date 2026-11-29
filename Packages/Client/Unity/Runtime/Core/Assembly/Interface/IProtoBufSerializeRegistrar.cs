using System;
using Fantasy.Assembly;

namespace Fantasy.Serialize
{
    public interface IProtoBufSerializeRegistrar : ISourceGenerator
    {
        RuntimeTypeHandle[] TypeHandles();
        Action<System.Buffers.IBufferWriter<byte>, Network.IMessage>[] SerializeDelegates();
        Func<global::System.IO.Stream, Network.IMessage>[] DeserializeDelegates();
    }
}
