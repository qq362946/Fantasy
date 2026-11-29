using System.Buffers;
using MemoryPack;

namespace Fantasy.Entitas;

// 实体的 MemoryPack 序列化。一个实体写成：
//   类型 Id(long) + Id(UInt128) + 用户字段(该类型自己生成的 Formatter) + 子组件个数(int) + 每个子组件(同样的格式，递归)
// Scene、PeerId、Parent 不写：它们只在运行时有意义，反序列化后由 Deserialize(scene) 重新建立。
public abstract partial class Entity
{
    // 当前线程是否正在为传送打包：是的话只写标了 Transfer 的实体。序列化是同步的，用完即恢复。
    [ThreadStatic] private static bool _transferOnly;

    private static bool Follows(EntityFactory factory) => _transferOnly ? factory.IsTransferable : factory.IsSerializable;

    /// <summary>
    /// 为传送打包一个实体：只包含它自己和标了 [EntitySerialize(Transfer = true)] 的组件。
    /// 数据格式和普通序列化相同，用 MemoryPackSerializer.Deserialize&lt;Entity&gt; 还原。
    /// </summary>
    internal static byte[] SerializeForTransfer(Entity entity)
    {
        _transferOnly = true;

        try
        {
            return MemoryPackSerializer.Serialize<Entity>(entity);
        }
        finally
        {
            _transferOnly = false;
        }
    }

    internal void WriteTo<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer) where TBufferWriter : IBufferWriter<byte>
    {
        var factory = _factory;

        if (!Follows(factory))
        {
            throw new MemoryPackSerializationException(_transferOnly
                ? $"{factory.TypeName} cannot be transferred: mark it [EntitySerialize(Transfer = true)] and [MemoryPackable], and declare it partial"
                : $"{factory.TypeName} cannot be serialized: mark it [EntitySerialize(MemoryPack = true)] and [MemoryPackable], and declare it partial");
        }

        writer.WriteUnmanaged(factory.TypeId);
        writer.WriteUnmanaged(Id);
        factory.Serialize(ref writer, this);
        // 先写个数：不跟随的组件不写，所以不能直接用表的 Count。
        writer.WriteUnmanaged(CountSerializable(_components) + CountSerializable(_multiComponents));
        WriteChildren(ref writer, _components);
        WriteChildren(ref writer, _multiComponents);
    }

    private static int CountSerializable<TKey>(Dictionary<TKey, Entity> children)
    {
        var count = 0;

        if (children != null)
        {
            foreach (var child in children.Values)
            {
                if (Follows(child._factory))
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static void WriteChildren<TKey, TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, Dictionary<TKey, Entity> children) where TBufferWriter : IBufferWriter<byte>
    {
        if (children == null)
        {
            return;
        }

        foreach (var child in children.Values)
        {
            if (Follows(child._factory))
            {
                child.WriteTo(ref writer);
            }
        }
    }

    internal static Entity ReadFrom(ref MemoryPackReader reader)
    {
        var typeId = reader.ReadUnmanaged<long>();

        if (!EntityFactory.TryGet(typeId, out var factory))
        {
            throw new MemoryPackSerializationException($"Entity type not found for type id {typeId}: the type was renamed, removed, or its assembly is not loaded");
        }

        var id = reader.ReadUnmanaged<UInt128>();
        var entity = factory.Deserialize(ref reader);
        entity._factory = factory;
        entity.Id = id;

        for (var count = reader.ReadUnmanaged<int>(); count > 0; count--)
        {
            // Attach 按子组件自己的类型决定放进哪张表，并建立 Parent。
            if (!entity.Attach(ReadFrom(ref reader)))
            {
                throw new MemoryPackSerializationException($"{factory.TypeName} contains duplicate components");
            }
        }

        return entity;
    }

    /// <summary>
    /// 从序列化数据还原一个实体并接入 Scene：等于 MemoryPackSerializer.Deserialize&lt;Entity&gt; 加上 <see cref="Deserialize(Scene)"/>。
    /// 返回的实体归调用方所有，不用时要 Dispose。data 为 null 时返回 null；数据里的实体不是 T 时抛出异常，不会接入 Scene。
    /// </summary>
    public static T Deserialize<T>(Scene scene, byte[] data) where T : Entity
    {
        if (data == null || MemoryPackSerializer.Deserialize<Entity>(data) is not { } entity)
        {
            return null;
        }

        if (entity is not T typed)
        {
            throw new InvalidCastException($"The data holds {entity._factory.TypeName}, not {typeof(T).FullName}");
        }

        typed.Deserialize(scene);
        return typed;
    }

    /// <summary>
    /// 把反序列化出来的实体（连同它下面的所有组件）接入 Scene：分配 PeerId、登记到 Scene、
    /// 执行 DeserializeSystem 并登记 Update。子组件的 DeserializeSystem 先于父实体执行。
    /// 反序列化出来的实体在调用这个方法之前不能使用（IsDisposed 为 true）。
    /// </summary>
    public void Deserialize(Scene scene)
    {
        // 已经接入过，或者是一个销毁了的实体（销毁后 Id 会清零）。
        if (PeerId != 0 || Id == 0)
        {
            Log.Error($"{_factory?.TypeName}: Deserialize can only be called once on an entity that came from deserialization");
            return;
        }

        // 先把整棵树接入 Scene 再执行系统：系统里可以放心访问父实体和兄弟组件，也可以增删组件。
        var entities = new List<Entity>();
        Bind(scene, entities);
        var scheduler = scene.EntitySystemScheduler;

        foreach (var entity in entities)
        {
            if (!entity.IsDisposed)
            {
                scheduler.Start(entity, true);
            }
        }
    }

    private void Bind(Scene scene, List<Entity> bound)
    {
        Scene = scene;
        PeerId = scene.PeerIdFactory.Create();
        scene.AddEntity(this);

        if (_components != null)
        {
            foreach (var child in _components.Values)
            {
                child.Bind(scene, bound);
            }
        }

        if (_multiComponents != null)
        {
            foreach (var child in _multiComponents.Values)
            {
                child.Bind(scene, bound);
            }
        }

        bound.Add(this);
    }
}
