using Fantasy.IdFactory;
using MemoryPack;

namespace Fantasy.Entitas;

/// <summary>
/// 标记接口：同一个父实体下可以挂多个同类型的实例，按 <see cref="Entity.Id"/> 区分。
/// 没有实现它的类型，在一个父实体下只能有一个实例。
/// </summary>
public interface IMultiComponent { }

/// <summary>
/// Entity 的抽象类，任何 Entity 必须继承它才可以使用。
/// </summary>
[MemoryPackable(GenerateType.NoGenerate)]
public abstract partial class Entity : IEntity, IObjectPool
{
    private static class Meta<T> where T : Entity, new()
    {
        public static readonly Action<Entity> ReturnToPool = static entity => ObjectPool<T>.Return((T)entity);
    }
    
    private EntityFactory _factory;
    private Dictionary<Type, Entity> _components;
    private Dictionary<long, Entity> _multiComponents;
    private Action<Entity> _returnToPool;
    
    internal EntityFactory Factory => _factory;

    /// <summary>
    /// 当前实体所归属的 Scene。
    /// </summary>
    [MemoryPackIgnore]
    public Scene Scene { get; private set; }

    /// <summary>
    /// 实体的 Id。普通组件和父实体共用同一个 Id，<see cref="IMultiComponent"/> 组件各有自己的 Id。
    /// </summary>
    [MemoryPackIgnore]
    public long Id { get; private set; }

    /// <summary>
    /// 实体的运行时 Id，每次创建都不同；销毁后为 0。
    /// </summary>
    [MemoryPackIgnore]
    public UInt128 PeerId { get; private set; }

    /// <summary>
    /// 和 <see cref="PeerId"/> 是同一个值。Unity 客户端的实体包里运行时 Id 叫 RuntimeId，用这个名字写的代码两端可以共用。
    /// 注意类型不同：这里是 <see cref="UInt128"/>，客户端是 long，共用的代码里用 var 接。
    /// </summary>
    [MemoryPackIgnore]
    public UInt128 RuntimeId => PeerId;

    /// <summary>
    /// 父实体；没有挂在任何实体下时为 null。
    /// </summary>
    [MemoryPackIgnore]
    public Entity Parent { get; private set; }

    [MemoryPackIgnore]
    public bool IsDisposed => PeerId == 0;

    /// <summary>
    /// 这个实体的类型是否支持用 MemoryPack 序列化：标了 [EntitySerialize(MemoryPack = true)]。
    /// </summary>
    [MemoryPackIgnore]
    public bool IsSerializable => _factory is { IsSerializable: true };

    /// <summary>
    /// 这个实体的类型是否参与传送：标了 [EntitySerialize(Transfer = true)]。
    /// </summary>
    [MemoryPackIgnore]
    public bool IsTransferable => _factory is { IsTransferable: true };

    /// <summary>
    /// 这个实体的类型是否支持保存到数据库：标了 [EntitySerialize(Database = true)]。
    /// </summary>
    [MemoryPackIgnore]
    public bool IsPersistable => _factory is { IsPersistable: true };

    bool IObjectPool.IsRented { get; set; }

    public T GetParent<T>() where T : Entity => Parent as T;

    /// <summary>
    /// 当前实体是直接挂在 Scene 或 Session 上的组件时，返回那个 Scene 或 Session；否则返回 null。
    /// </summary>
    public T GetHost<T>() where T : class, IComponentHost => (Parent as ComponentRoot)?.Host as T;

    #region Create

    /// <summary>
    /// 创建一个实体并执行它的 Awake，Id 由 Scene 生成。
    /// </summary>
    /// <param name="scene">所属的 Scene</param>
    /// <param name="isPool">是否从对象池创建；是的话销毁时会回到对象池</param>
    public static T Create<T>(Scene scene, bool isPool = true) where T : Entity, new()
    {
        return Create<T>(scene, scene.EntityIdFactory.Create, isPool);
    }

    /// <summary>
    /// 创建一个指定 Id 的实体。
    /// </summary>
    public static T Create<T>(Scene scene, long id, bool isPool = true) where T : Entity, new()
    {
        var entity = CreateCore<T>(scene, id, isPool);
        scene.EntitySystemScheduler.Start(entity);
        return entity;
    }

    /// <summary>
    /// 按运行时类型创建一个实体并执行它的 Awake，Id 由 Scene 生成。类型没有注册时抛异常。
    /// </summary>
    public static Entity Create(Scene scene, Type type, bool isPool = true)
    {
        return Create(scene, type, scene.EntityIdFactory.Create, isPool);
    }

    /// <summary>
    /// 按运行时类型创建一个指定 Id 的实体并执行它的 Awake。类型没有注册时抛异常。
    /// </summary>
    public static Entity Create(Scene scene, Type type, long id, bool isPool = true)
    {
        var scheduler = scene.EntitySystemScheduler;
        var entity = EntityFactory.Get(type).Create(scene, id, isPool);
        scheduler.Start(entity);
        return entity;
    }

    // 只创建并登记到 Scene，不执行 Awake：组件要先挂到父实体上再 Awake。
    internal static T CreateCore<T>(Scene scene, long id, bool isPool) where T : Entity, new()
    {
        T entity;

        if (isPool)
        {
            entity = ObjectPool<T>.Rent();
            entity._returnToPool = Meta<T>.ReturnToPool;
        }
        else
        {
            entity = new T();
        }

        entity._factory = EntityFactory.For<T>();
        entity.Scene = scene;
        entity.Id = id;
        entity.PeerId = scene.PeerIdFactory.Create();
        scene.AddEntity(entity);
        return entity;
    }

    #endregion

    #region AddComponent

    /// <summary>
    /// 创建一个组件并挂到当前实体上，然后执行它的 Awake。同类型已存在（且不是 <see cref="IMultiComponent"/>）时返回 null。
    /// </summary>
    public T AddComponent<T>(bool isPool = true) where T : Entity, new()
    {
        return AddComponent<T>(EntityFactory.For<T>().IsMulti ? Scene.EntityIdFactory.Create : Id, isPool);
    }

    /// <summary>
    /// 创建一个指定 Id 的组件并挂到当前实体上，失败时返回 null。
    /// </summary>
    public T AddComponent<T>(long id, bool isPool = true) where T : Entity, new()
    {
        // 先检查再创建：失败时不产生实体，也就不会出现没有 Awake 却执行了 Destroy 的情况。
        if (EntityFactory.For<T>().IsMulti
                ? _multiComponents != null && _multiComponents.ContainsKey(id)
                : _components != null && _components.ContainsKey(typeof(T)))
        {
            Log.Error($"{EntityFactory.For<T>().TypeName}: already exists on {_factory.TypeName}");
            return null;
        }

        var scene = Scene;
        var component = CreateCore<T>(scene, id, isPool);
        Attach(component);
        scene.EntitySystemScheduler.Start(component);
        return component;
    }

    /// <summary>
    /// 按运行时类型创建一个组件并挂到当前实体上，然后执行它的 Awake。
    /// 同类型已存在（且不是 <see cref="IMultiComponent"/>）时返回 null；类型没有注册时抛异常。
    /// </summary>
    public Entity AddComponent(Type type, bool isPool = true)
    {
        var factory = EntityFactory.Get(type);
        var isMulti = factory.IsMulti;

        // 多实例组件每次都拿新 Id，不会重复，只有普通组件需要查重。
        if (!isMulti && _components != null && _components.ContainsKey(type))
        {
            Log.Error($"{factory.TypeName}: already exists on {_factory.TypeName}");
            return null;
        }

        var scene = Scene;
        var scheduler = scene.EntitySystemScheduler;
        var component = factory.Create(scene, isMulti ? scene.EntityIdFactory.Create : Id, isPool);
        Attach(component);
        scheduler.Start(component);
        return component;
    }

    /// <summary>
    /// 把一个已存在的实体挂到当前实体上；它原来有父实体的话会先从那里移走。
    /// 失败时返回 false，并且该实体保持原样，仍留在原来的父实体下。
    /// </summary>
    public bool AddComponent(Entity component)
    {
        if (component == null || component.IsDisposed)
        {
            Log.Error($"{_factory.TypeName}: cannot add a null or disposed component");
            return false;
        }

        if (component.Parent == this)
        {
            return true;
        }

        if (component.Scene != Scene)
        {
            Log.Error($"{component._factory.TypeName}: cannot add a component that belongs to another Scene");
            return false;
        }

        // 不能把自己或自己的祖先挂到自己下面，否则会成环。
        for (var ancestor = this; ancestor != null; ancestor = ancestor.Parent)
        {
            if (ancestor == component)
            {
                Log.Error($"{component._factory.TypeName}: cannot add an entity to itself or to one of its descendants");
                return false;
            }
        }

        return Attach(component);
    }

    private bool Attach(Entity component)
    {
        // 先放进当前实体，成功后才从旧父实体移走：失败时组件不会变成没有父实体的孤儿。
        if (component is IMultiComponent)
        {
            _multiComponents ??= new Dictionary<long, Entity>();

            if (!_multiComponents.TryAdd(component.Id, component))
            {
                Log.Error($"{component._factory.TypeName}: a component with the same Id already exists");
                return false;
            }
        }
        else
        {
            _components ??= new Dictionary<Type, Entity>();

            if (!_components.TryAdd(component._factory.Type, component))
            {
                Log.Error($"{component._factory.TypeName}: already exists, implement IMultiComponent to add several components of the same type");
                return false;
            }
        }

        component.Parent?.Detach(component);
        component.Parent = this;
        return true;
    }

    private void Detach(Entity component)
    {
        if (component is IMultiComponent)
        {
            _multiComponents.Remove(component.Id);
        }
        else
        {
            _components.Remove(component._factory.Type);
        }

        component.Parent = null;
    }

    #endregion

    #region GetComponent

    public bool HasComponent<T>() where T : Entity
    {
        return _components != null && _components.ContainsKey(typeof(T));
    }

    /// <summary>
    /// 查找当前实体上的组件，没有时返回 null。
    /// </summary>
    public T GetComponent<T>() where T : Entity
    {
        return _components != null && _components.TryGetValue(typeof(T), out var component) ? (T)component : null;
    }

    /// <summary>
    /// 按 Id 查找 <see cref="IMultiComponent"/> 组件；Id 不存在或类型不是 T 时返回 null。
    /// </summary>
    public T GetComponent<T>(long id) where T : Entity, IMultiComponent
    {
        return _multiComponents != null && _multiComponents.TryGetValue(id, out var component) ? component as T : null;
    }

    public bool HasComponent(Type type)
    {
        return _components != null && _components.ContainsKey(type);
    }

    /// <summary>
    /// 按运行时类型查找当前实体上的组件，没有时返回 null。
    /// </summary>
    public Entity GetComponent(Type type)
    {
        return _components != null && _components.TryGetValue(type, out var component) ? component : null;
    }

    public T GetOrAddComponent<T>(bool isPool = true) where T : Entity, new()
    {
        return GetComponent<T>() ?? AddComponent<T>(isPool);
    }

    /// <summary>
    /// 当前实体下的普通组件。遍历期间不要增删组件。
    /// </summary>
    [MemoryPackIgnore]
    public IReadOnlyCollection<Entity> Components => _components?.Values ?? (IReadOnlyCollection<Entity>)Array.Empty<Entity>();

    /// <summary>
    /// 当前实体下的 <see cref="IMultiComponent"/> 组件。遍历期间不要增删组件。
    /// </summary>
    [MemoryPackIgnore]
    public IReadOnlyCollection<Entity> MultiComponents => _multiComponents?.Values ?? (IReadOnlyCollection<Entity>)Array.Empty<Entity>();

    #endregion

    #region RemoveComponent

    /// <summary>
    /// 移除当前实体上的组件。
    /// </summary>
    /// <param name="isDispose">true 销毁该组件；false 只是从当前实体上取下来，组件仍然可用</param>
    public void RemoveComponent<T>(bool isDispose = true) where T : Entity
    {
        if (_components != null && _components.TryGetValue(typeof(T), out var component))
        {
            Release(component, isDispose);
        }
    }

    /// <summary>
    /// 按 Id 移除 <see cref="IMultiComponent"/> 组件；类型不是 T 时不处理。
    /// </summary>
    public void RemoveComponent<T>(long id, bool isDispose = true) where T : Entity, IMultiComponent
    {
        if (_multiComponents != null && _multiComponents.TryGetValue(id, out var component) && component is T)
        {
            Release(component, isDispose);
        }
    }

    /// <summary>
    /// 移除指定的组件；它不在当前实体下时不处理。
    /// </summary>
    public void RemoveComponent(Entity component, bool isDispose = true)
    {
        if (component != null && component.Parent == this)
        {
            Release(component, isDispose);
        }
    }

    private void Release(Entity component, bool isDispose)
    {
        if (isDispose)
        {
            // 组件的 Dispose 会把自己从当前实体上移走。
            component.Dispose();
        }
        else
        {
            Detach(component);
        }
    }

    #endregion

    #region Dispose

    /// <summary>
    /// 销毁当前实体，它下面的所有组件也会一起销毁。
    /// 子类重写时先清理自己的字段（对象池会复用这个实例），最后调用 base.Dispose()。
    /// </summary>
    public virtual void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        var scene = Scene;
        var peerId = PeerId;
        // 先标记为已销毁：下面销毁子组件时，它们据此不再回头修改当前实体的表。
        PeerId = 0;

        DisposeChildren(_components);
        DisposeChildren(_multiComponents);
        scene.EntitySystemScheduler.Destroy(this);

        var parent = Parent;

        if (parent != null)
        {
            if (parent.IsDisposed)
            {
                Parent = null;
            }
            else
            {
                parent.Detach(this);
            }
        }

        scene.RemoveEntity(peerId, false);
        Scene = null;
        Id = 0;

        var returnToPool = _returnToPool;

        if (returnToPool != null)
        {
            _returnToPool = null;
            returnToPool(this);
        }
    }

    private static void DisposeChildren<TKey>(Dictionary<TKey, Entity> children)
    {
        if (children == null || children.Count == 0)
        {
            return;
        }

        foreach (var child in children.Values)
        {
            try
            {
                child.Dispose();
            }
            catch (Exception e)
            {
                Log.Error(e);
            }
        }

        children.Clear();
    }

    #endregion
}
