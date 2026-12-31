using System.Buffers.Binary;
using Fantasy.Helper;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;

namespace Fantasy.Entitas;

// 实体的 Bson 序列化（保存到数据库用）。一个实体写成一个文档：
//   { _id: Id(Int64), _t: 类型完整名, 用户字段..., _c: [ 子组件文档(同样的格式，递归) ] }
// 用户字段由源码生成器为每个标了 [EntitySerialize(Database = true)] 的类型生成读写代码，运行时没有反射。
// 只有标了 Database 的组件才跟随，其中标了 [SeparateTable] 的不写在这里（它们单独存一条记录）；Scene、PeerId、Parent 不写，读出来后用 Deserialize(scene) 接入 Scene。
public abstract partial class Entity
{
    internal void WriteBson(IBsonWriter writer)
    {
        var factory = _factory;

        if (!factory.IsPersistable || factory.BsonWrite == null)
        {
            throw new BsonSerializationException($"{factory.TypeName} cannot be saved to the database: mark it [EntitySerialize(Database = true)] and build its assembly with the Fantasy source generator");
        }

        writer.WriteStartDocument();
        writer.WriteName("_id");
        writer.WriteInt64(Id);
        writer.WriteName("_t");
        writer.WriteString(factory.TypeName);
        factory.BsonWrite(writer, this);

        if (HasPersistable(_components) || HasPersistable(_multiComponents))
        {
            writer.WriteName("_c");
            writer.WriteStartArray();
            WriteBsonChildren(writer, _components);
            WriteBsonChildren(writer, _multiComponents);
            writer.WriteEndArray();
        }

        writer.WriteEndDocument();
    }

    private static bool HasPersistable<TKey>(Dictionary<TKey, Entity> children)
    {
        if (children != null)
        {
            foreach (var child in children.Values)
            {
                if (child._factory.IsEmbedded)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void WriteBsonChildren<TKey>(IBsonWriter writer, Dictionary<TKey, Entity> children)
    {
        if (children == null)
        {
            return;
        }

        foreach (var child in children.Values)
        {
            if (child._factory.IsEmbedded)
            {
                child.WriteBson(writer);
            }
        }
    }

    // 还不知道实体类型时用的解码器：只认 _id、_t、_c。每个线程一个，用完即弃，可以重入。
    [ThreadStatic] private static TrieNameDecoder<int> _reservedDecoder;

    // 把从数据库单独加载回来的组件挂到当前实体上（分表）。
    internal bool AttachLoaded(Entity component) => Attach(component);

    internal static Entity ReadBson(IBsonReader reader)
    {
        Entity entity = null;
        long id = 0;
        // 成员名不解码成字符串：解码器直接拿字节在前缀树里匹配，得到成员的序号。
        var decoder = _reservedDecoder ??= new TrieNameDecoder<int>(EntityBson.ReservedNames);
        reader.ReadStartDocument();

        while (reader.ReadBsonType() != BsonType.EndOfDocument)
        {
            var name = reader.ReadName(decoder);
            var index = decoder.Found ? decoder.Value : EntityBson.Unknown;

            if (index == EntityBson.IdName)
            {
                id = EntityBson.ReadInt64(reader);
                continue;
            }

            if (index == EntityBson.TypeName)
            {
                var typeName = reader.ReadString();

                if (!EntityFactory.TryGet(HashCodeHelper.ComputeHash64(typeName), out var factory) || factory.BsonRead == null)
                {
                    throw new BsonSerializationException($"Entity type {typeName} cannot be read from the database: the type was renamed, removed, its assembly is not loaded, or it is no longer marked [EntitySerialize(Database = true)]");
                }

                entity = factory.New();
                entity._factory = factory;
                // 知道类型了：换成这个类型的解码器，认得它的全部成员名。
                decoder = factory.BsonDecoder();
                continue;
            }

            if (entity == null)
            {
                throw new BsonSerializationException($"Entity document is missing _t before '{name}'");
            }

            if (index == EntityBson.ChildrenName)
            {
                reader.ReadStartArray();

                while (reader.ReadBsonType() != BsonType.EndOfDocument)
                {
                    // Attach 按子组件自己的类型决定放进哪张表，并建立 Parent。
                    if (!entity.Attach(ReadBson(reader)))
                    {
                        throw new BsonSerializationException($"{entity._factory.TypeName} contains duplicate components");
                    }
                }

                reader.ReadEndArray();
            }
            else if (index >= 0)
            {
                entity._factory.BsonRead(reader, index, entity);
            }
            else
            {
                // 数据里有、类型上已经没有的字段：跳过，方便删字段。
                reader.SkipValue();
            }
        }

        reader.ReadEndDocument();

        if (entity == null)
        {
            throw new BsonSerializationException("Entity document is missing _t");
        }

        entity.Id = id;
        return entity;
    }
}

/// <summary>
/// 实体的 Bson 序列化器：已注册为 <see cref="Entity"/> 的序列化器，实际类型写在文档的 _t 里。
/// 读出来的实体还没有接入 Scene，使用前要调用 <see cref="Entity.Deserialize(Scene)"/>。
/// </summary>
public sealed class EntityBsonSerializer : SerializerBase<Entity>
{
    public static readonly EntityBsonSerializer Instance = new();

    public override void Serialize(BsonSerializationContext context, BsonSerializationArgs args, Entity value)
    {
        if (value == null)
        {
            context.Writer.WriteNull();
        }
        else
        {
            value.WriteBson(context.Writer);
        }
    }

    public override Entity Deserialize(BsonDeserializationContext context, BsonDeserializationArgs args)
    {
        return EntityBson.IsNull(context.Reader) ? null : Entity.ReadBson(context.Reader);
    }
}

/// <summary>
/// 生成的 Bson 读写代码用到的公共方法。业务代码不需要直接调用。
/// </summary>
public static class EntityBson
{
    // 实体文档里框架自己的三个名字，在成员名的前缀树里用负数表示；成员的序号从 0 开始。
    internal const int Unknown = int.MinValue;
    internal const int IdName = -1;
    internal const int TypeName = -2;
    internal const int ChildrenName = -3;

    internal static readonly BsonTrie<int> ReservedNames = EntityNames();

    // 成员在库里的名字：(声明它的类型的完整名, 成员名) -> 库里的名字。只有会保存的成员才在表里。
    // 键用类型名而不是 Type：不持有热重载程序集里的类型，不妨碍它卸载。
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, string), string> MemberNames = new();

    /// <summary>
    /// 由生成的代码在程序集加载时调用：登记一个成员在库里的名字。
    /// </summary>
    public static void Name(string type, string member, string element) => MemberNames[(type, member)] = element;

    internal static bool TryGetName(System.Reflection.MemberInfo member, out string element)
    {
        var type = member.DeclaringType;

        if (type is { IsGenericType: true })
        {
            type = type.GetGenericTypeDefinition();
        }

        return MemberNames.TryGetValue((type?.FullName, member.Name), out element);
    }

    /// <summary>
    /// 建一棵成员名的前缀树：名字 -> 它在参数里的序号。读的时候直接拿字节匹配，不用把名字解码成字符串。
    /// </summary>
    public static BsonTrie<int> Names(params string[] names)
    {
        var trie = new BsonTrie<int>();

        for (var i = 0; i < names.Length; i++)
        {
            trie.Add(names[i], i);
        }

        return trie;
    }

    /// <summary>
    /// 实体用的前缀树：在成员名之外加上框架自己的 _id、_t、_c。
    /// </summary>
    public static BsonTrie<int> EntityNames(params string[] names)
    {
        var trie = Names(names);
        trie.Add("_id", IdName);
        trie.Add("_t", TypeName);
        trie.Add("_c", ChildrenName);
        return trie;
    }

    /// <summary>
    /// 当前值是 null 时读掉它并返回 true。
    /// </summary>
    public static bool IsNull(IBsonReader reader)
    {
        if (reader.GetCurrentBsonType() != BsonType.Null)
        {
            return false;
        }

        reader.ReadNull();
        return true;
    }

    // 读整数和浮点数时不要求存的类型完全一致：字段从 int 改成 long、从 int 改成 float 后旧数据还能读。
    public static long ReadInt64(IBsonReader reader)
    {
        return reader.GetCurrentBsonType() switch
        {
            BsonType.Int32 => reader.ReadInt32(),
            BsonType.Double => (long)reader.ReadDouble(),
            _ => reader.ReadInt64()
        };
    }

    public static double ReadDouble(IBsonReader reader)
    {
        return reader.GetCurrentBsonType() switch
        {
            BsonType.Int32 => reader.ReadInt32(),
            BsonType.Int64 => reader.ReadInt64(),
            _ => reader.ReadDouble()
        };
    }

    public static void WriteString(IBsonWriter writer, string value)
    {
        if (value == null)
        {
            writer.WriteNull();
        }
        else
        {
            writer.WriteString(value);
        }
    }

    public static string ReadString(IBsonReader reader) => IsNull(reader) ? null : reader.ReadString();

    public static void WriteBytes(IBsonWriter writer, byte[] value)
    {
        if (value == null)
        {
            writer.WriteNull();
        }
        else
        {
            writer.WriteBytes(value);
        }
    }

    public static byte[] ReadBytes(IBsonReader reader) => IsNull(reader) ? null : reader.ReadBytes();

    // Bson 的时间只精确到毫秒，读出来一律是 UTC。
    // 用驱动的 BsonUtils.ToUniversalTime：DateTime.MinValue / MaxValue 原样保留，不按本机时区偏移（否则东八区存 MaxValue 会少 8 小时）。
    public static void WriteDateTime(IBsonWriter writer, DateTime value) => writer.WriteDateTime(BsonUtils.ToMillisecondsSinceEpoch(BsonUtils.ToUniversalTime(value)));

    public static DateTime ReadDateTime(IBsonReader reader) => BsonUtils.ToDateTimeFromMillisecondsSinceEpoch(reader.ReadDateTime());

    // Bson 没有 128 位整数：存成 16 字节的 Binary，大端，所以按字节比较的顺序和数值顺序一致。
    [ThreadStatic] private static byte[] _uint128Buffer;

    internal static byte[] ToBytes(UInt128 value)
    {
        var bytes = new byte[16];
        BinaryPrimitives.WriteUInt128BigEndian(bytes, value);
        return bytes;
    }

    public static void WriteUInt128(IBsonWriter writer, UInt128 value)
    {
        // 二进制写入器当场把字节拷走，可以复用缓冲区；别的写入器（比如写成 BsonDocument）会留着这个数组，必须给新的。
        var bytes = writer is BsonBinaryWriter ? _uint128Buffer ??= new byte[16] : new byte[16];
        BinaryPrimitives.WriteUInt128BigEndian(bytes, value);
        writer.WriteBytes(bytes);
    }

    public static UInt128 ReadUInt128(IBsonReader reader) => BinaryPrimitives.ReadUInt128BigEndian(reader.ReadBytes());
}
