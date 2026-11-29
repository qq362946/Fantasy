using System.Buffers;
using System.Collections.Concurrent;
using Fantasy.Helper;
using Fantasy.Serialize;
using MemoryPack;

namespace Fantasy.Entitas;

/// <summary>
/// 每个实体类型一个：按运行时 <see cref="Type"/> 创建实体，以及序列化时在"类型 Id"和具体类型之间转换。
/// 由源码生成器写出 <c>EntityFactory.Of&lt;T&gt;()</c>：T 在编译期就确定，所以不需要反射，也能走 T 自己的对象池和 Formatter。
/// </summary>
public abstract class EntityFactory
{
    // 全局表：MemoryPack 的 Formatter 是全局的，反序列化时不知道实体属于哪个 Scene，所以不能按 Scene 存。
    private static readonly ConcurrentDictionary<Type, EntityFactory> ByType = new();
    private static readonly ConcurrentDictionary<long, EntityFactory> ByTypeId = new();

    internal readonly Type Type;
    internal readonly RuntimeTypeHandle TypeHandle;
    internal readonly string TypeName;

    /// <summary>
    /// 这个类型是否实现了 <see cref="IMultiComponent"/>。
    /// </summary>
    internal readonly bool IsMulti;

    /// <summary>
    /// 写进序列化数据里的类型标识：类型完整名的 64 位哈希，跨进程、跨版本稳定（只要不改名）。
    /// </summary>
    internal readonly long TypeId;

    /// <summary>
    /// 这个类型是否标了 [EntitySerialize(MemoryPack = true)]：由生成的注册器通过 <see cref="Of{T}(bool, bool, bool)"/> 写入。
    /// 为 false 的实体不能被序列化，作为组件时在序列化中被跳过。
    /// </summary>
    internal bool IsSerializable;

    /// <summary>
    /// 这个类型是否标了 [EntitySerialize(Transfer = true)]。为 false 的实体传送时不会被带走。
    /// </summary>
    internal bool IsTransferable;

    /// <summary>
    /// 这个类型是否标了 [EntitySerialize(Database = true)]。和 MemoryPack 无关，不要求 [MemoryPackable]。
    /// </summary>
    internal bool IsPersistable;

    // 生成的 Bson 读写代码：写出用户字段；按成员序号读入一个用户字段；取当前线程上这个类型的成员名解码器。没有生成时为 null。
    internal Action<MongoDB.Bson.IO.IBsonWriter, Entity> BsonWrite;
    internal Action<MongoDB.Bson.IO.IBsonReader, int, Entity> BsonRead;
    internal Func<MongoDB.Bson.IO.TrieNameDecoder<int>> BsonDecoder;

    /// <summary>
    /// 标了 [SeparateTable] 的组件：它是谁的组件，以及单独存进哪个集合。没标时都是 null。
    /// </summary>
    internal Type SeparateRoot;
    internal string SeparateTable;

    /// <summary>
    /// 作为组件时是否和父实体存在同一条记录里：可以保存，并且没有分表。
    /// </summary>
    internal bool IsEmbedded => IsPersistable && SeparateTable == null;

    // 类型是否有 MemoryPack 生成的 Formatter。生成器已经保证打开了 MemoryPack 或 Transfer 的类型一定有，这里只是最后一道防线。
    private readonly bool _isMemoryPackable;

    static EntityFactory()
    {
        MemoryPackFormatterProvider.Register(new EntityFormatter());
        Fantasy.Database.BsonRegistration.Ensure();
    }

    // 每个类型只在第一次用到时算一次；之后实体身上直接带着工厂，运行中不再查询类型信息。
    private EntityFactory(Type type, bool isMulti, bool isMemoryPackable)
    {
        Type = type;
        TypeHandle = type.TypeHandle;
        TypeName = type.FullName;
        TypeId = HashCodeHelper.ComputeHash64(TypeName);
        IsMulti = isMulti;
        _isMemoryPackable = isMemoryPackable;
    }

    internal abstract Entity Create(Scene scene, UInt128 id, bool isPool);

    // 一个还没有接入 Scene 的空实例，给 Bson 反序列化填字段用。
    internal abstract Entity New();

    internal abstract void Serialize<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, Entity entity) where TBufferWriter : IBufferWriter<byte>;

    internal abstract Entity Deserialize(ref MemoryPackReader reader);

    internal static EntityFactory For<T>() where T : Entity, new() => Factory<T>.Instance;

    public static EntityFactory Of<T>() where T : Entity, new()
    {
        var factory = Factory<T>.Instance;
        Register(factory);
        return factory;
    }

    /// <summary>
    /// 由生成的注册器调用：登记实体类型，并写入它是否参与序列化、是否参与传送、是否支持保存到数据库（编译期从 [EntitySerialize] 读出来的）。
    /// </summary>
    public static EntityFactory Of<T>(bool isSerializable, bool isTransferable, bool isPersistable) where T : Entity, new()
    {
        var factory = Of<T>();
        factory.IsSerializable = isSerializable && factory._isMemoryPackable;
        factory.IsTransferable = isTransferable && factory._isMemoryPackable;
        factory.IsPersistable = isPersistable;
        return factory;
    }

    /// <summary>
    /// 由生成的注册器调用：在上面的基础上写入这个类型生成的 Bson 读写代码。
    /// </summary>
    public static EntityFactory Of<T>(bool isSerializable, bool isTransferable, bool isPersistable,
        Action<MongoDB.Bson.IO.IBsonWriter, Entity> bsonWrite, Action<MongoDB.Bson.IO.IBsonReader, int, Entity> bsonRead,
        Func<MongoDB.Bson.IO.TrieNameDecoder<int>> bsonDecoder) where T : Entity, new()
    {
        var factory = Of<T>(isSerializable, isTransferable, isPersistable);
        factory.BsonWrite = bsonWrite;
        factory.BsonRead = bsonRead;
        factory.BsonDecoder = bsonDecoder;
        return factory;
    }

    /// <summary>
    /// 由生成的注册器调用：写入 [SeparateTable] 的内容。
    /// </summary>
    public EntityFactory InSeparateTable(Type rootType, string collectionName)
    {
        SeparateRoot = rootType;
        SeparateTable = collectionName;
        return this;
    }

    /// <summary>
    /// 一个实体类型的全部分表组件类型：声明给它或它的基类的。
    /// </summary>
    internal static IEnumerable<EntityFactory> SeparateTablesOf(Type rootType)
    {
        // 每次加载实体时遍历一遍全部实体类型：相对随后的数据库查询可以忽略，换来的是不用维护第二张表。
        foreach (var factory in ByType.Values)
        {
            if (factory.SeparateTable != null && factory.SeparateRoot.IsAssignableFrom(rootType))
            {
                yield return factory;
            }
        }
    }

    internal static bool TryGet(Type type, out EntityFactory factory) => ByType.TryGetValue(type, out factory);

    internal static void Register(EntityFactory factory)
    {
        var existing = ByTypeId.GetOrAdd(factory.TypeId, factory);

        if (!ReferenceEquals(existing, factory))
        {
            if (existing.TypeName != factory.TypeName)
            {
                throw new InvalidOperationException($"Entity type id collision: {factory.TypeName} and {existing.TypeName} have the same id {factory.TypeId}, please rename one of them");
            }

            // 同名的另一个 Type：热重载后的新版本，替换掉旧版本。
            ByTypeId[factory.TypeId] = factory;
        }

        ByType[factory.Type] = factory;
    }

    internal static void Unregister(EntityFactory factory)
    {
        // 只移除它自己：同名类型已经被新版本替换时不动新版本。
        ByType.TryRemove(new KeyValuePair<Type, EntityFactory>(factory.Type, factory));
        ByTypeId.TryRemove(new KeyValuePair<long, EntityFactory>(factory.TypeId, factory));
    }

    internal static EntityFactory Get(Type type)
    {
        if (ByType.TryGetValue(type, out var factory))
        {
            return factory;
        }

        throw new InvalidOperationException($"{type.FullName} is not a registered Entity type: it must be a non-abstract, non-generic class that inherits Entity, has a public parameterless constructor, and lives in an assembly built with the Fantasy source generator.");
    }

    internal static bool TryGet(long typeId, out EntityFactory factory)
    {
        return ByTypeId.TryGetValue(typeId, out factory);
    }

    private sealed class Factory<T>() : EntityFactory(
        typeof(T),
        typeof(IMultiComponent).IsAssignableFrom(typeof(T)),
        typeof(IMemoryPackable<T>).IsAssignableFrom(typeof(T))) where T : Entity, new()
    {
        public static readonly Factory<T> Instance = new();

        internal override Entity Create(Scene scene, UInt128 id, bool isPool) => Entity.CreateCore<T>(scene, id, isPool);

        internal override Entity New() => new T();

        internal override void Serialize<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, Entity entity)
        {
            var value = (T)entity;
            writer.GetFormatter<T>().Serialize(ref writer, ref value);
        }

        internal override Entity Deserialize(ref MemoryPackReader reader)
        {
            T value = null;
            reader.GetFormatter<T>().Deserialize(ref reader, ref value);
            return value;
        }
    }
}
