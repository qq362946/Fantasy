using Fantasy.Entitas;
using MemoryPack;
#pragma warning disable CS9074 // The 'scoped' modifier of parameter doesn't match overridden or implemented member.

namespace Fantasy.Serialize;

/// <summary>
/// 以基类 <see cref="Entity"/> 的身份序列化实体：数据里带类型 Id，反序列化时还原成具体类型。
/// 要连同 Id 和子组件一起序列化，必须按 Entity 来序列化（例如 MemoryPackSerialize.Serialize&lt;Entity&gt;(unit)），
/// 按具体类型序列化只会写出该类型自己的字段。
/// </summary>
public sealed class EntityFormatter : MemoryPackFormatter<Entity>
{
    public override void Serialize<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, scoped ref Entity value)
    {
        if (value == null)
        {
            writer.WriteUnmanaged((byte)0);
            return;
        }

        writer.WriteUnmanaged((byte)1);
        value.WriteTo(ref writer);
    }

    public override void Deserialize(ref MemoryPackReader reader, scoped ref Entity value)
    {
        value = reader.ReadUnmanaged<byte>() == 0 ? null : Entity.ReadFrom(ref reader);
    }
}
