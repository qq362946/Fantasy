using Fantasy.Assembly;
using Fantasy.DataStructure.Dictionary;
using Fantasy.Entitas;
using Fantasy.Tasks;

namespace Fantasy;

/// <summary>
/// 实体生命周期系统的调度器：按实体类型找到 Awake / Update / Destroy 系统并执行。
/// </summary>
public sealed class EntitySystemScheduler : IAssemblyLifecycle
{
    private readonly struct UpdateEntry(Entity entity, IEntitySystem system)
    {
        public readonly Entity Entity = entity;
        // 登记时的 PeerId。实体销毁（或被对象池复用）后 PeerId 会变，据此判断这一条已经失效。
        public readonly UInt128 PeerId = entity.PeerId;
        public readonly IEntitySystem System = system;
    }

    private Scene _scene;

    private RuntimeTypeHandleFrozenDictionary<IEntitySystem> _awakeSystems;
    private RuntimeTypeHandleFrozenDictionary<IEntitySystem> _updateSystems;
    private RuntimeTypeHandleFrozenDictionary<IEntitySystem> _destroySystems;
    private RuntimeTypeHandleFrozenDictionary<IEntitySystem> _deserializeSystems;
    private RuntimeTypeHandleFrozenDictionary<IEntitySystem> _transferOutSystems;
    private RuntimeTypeHandleFrozenDictionary<IEntitySystem> _transferInSystems;

    private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> _awakeMerger = new();
    private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> _updateMerger = new();
    private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> _destroyMerger = new();
    private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> _deserializeMerger = new();
    private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> _transferOutMerger = new();
    private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> _transferInMerger = new();

    // 直接存实体引用和系统，Update 时不用再按 Id 回 Scene 查实体。
    private readonly List<UpdateEntry> _updates = new();

    public EntitySystemScheduler()
    {
        // 还没有加载任何程序集时也可以创建、销毁实体（没有系统，直接返回）。
        _awakeSystems = _awakeMerger.GetFrozenDictionary();
        _updateSystems = _updateMerger.GetFrozenDictionary();
        _destroySystems = _destroyMerger.GetFrozenDictionary();
        _deserializeSystems = _deserializeMerger.GetFrozenDictionary();
        _transferOutSystems = _transferOutMerger.GetFrozenDictionary();
        _transferInSystems = _transferInMerger.GetFrozenDictionary();
    }

    #region AssemblyManifest

    internal async FTask<EntitySystemScheduler> Initialize(Scene scene)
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
            var registrar = assemblyManifest.GetSourceGenerator<IEntitySystemRegistrar>("EntitySystemRegistrar");
            var indices = registrar.GetSceneIndices(_scene.SceneType);
            var typeHandles = registrar.EntityTypeHandles();
            var systems = registrar.Systems();

            Merge<IAwakeSystem>(_awakeMerger, assemblyManifestId, indices, typeHandles, systems);
            Merge<IUpdateSystem>(_updateMerger, assemblyManifestId, indices, typeHandles, systems);
            Merge<IDestroySystem>(_destroyMerger, assemblyManifestId, indices, typeHandles, systems);
            Merge<IDeserializeSystem>(_deserializeMerger, assemblyManifestId, indices, typeHandles, systems);
            Merge<ITransferOutSystem>(_transferOutMerger, assemblyManifestId, indices, typeHandles, systems);
            Merge<ITransferInSystem>(_transferInMerger, assemblyManifestId, indices, typeHandles, systems);

            // 实体类型登记在全局表里（生成的注册器构造时已经登记过一次）；这里再登记是为了同一份清单卸载后重新加载的情况。
            foreach (var factory in registrar.Factories())
            {
                EntityFactory.Register(factory);
            }

            Refresh();
        });
    }

    public Task OnUnload(AssemblyManifest assemblyManifest)
    {
        var assemblyManifestId = assemblyManifest.AssemblyManifestId;

        return AssemblyLifecycle.RunOnContext(_scene.Context, () =>
        {
            _awakeMerger.Remove(assemblyManifestId);
            _updateMerger.Remove(assemblyManifestId);
            _destroyMerger.Remove(assemblyManifestId);
            _deserializeMerger.Remove(assemblyManifestId);
            _transferOutMerger.Remove(assemblyManifestId);
            _transferInMerger.Remove(assemblyManifestId);

            // 不移除的话全局表会一直引用被卸载程序集里的类型，程序集无法回收。每个 Scene 都会走到这里，重复移除没有影响。
            foreach (var factory in assemblyManifest.GetSourceGenerator<IEntitySystemRegistrar>("EntitySystemRegistrar").Factories())
            {
                EntityFactory.Unregister(factory);
            }

            Refresh();
        });
    }

    private static void Merge<TSystem>(TypeHandleMergerFrozenDictionary<IEntitySystem> merger, long assemblyManifestId, int[] indices, RuntimeTypeHandle[] typeHandles, IEntitySystem[] systems)
    {
        var keys = new List<RuntimeTypeHandle>();
        var values = new List<IEntitySystem>();

        foreach (var index in indices)
        {
            if (systems[index] is TSystem)
            {
                keys.Add(typeHandles[index]);
                values.Add(systems[index]);
            }
        }

        if (keys.Count > 0)
        {
            merger.Add(assemblyManifestId, keys.ToArray(), values.ToArray());
        }
        else
        {
            merger.Remove(assemblyManifestId);
        }
    }

    private void Refresh()
    {
        _awakeSystems = _awakeMerger.GetFrozenDictionary();
        _updateSystems = _updateMerger.GetFrozenDictionary();
        _destroySystems = _destroyMerger.GetFrozenDictionary();
        _deserializeSystems = _deserializeMerger.GetFrozenDictionary();
        _transferOutSystems = _transferOutMerger.GetFrozenDictionary();
        _transferInSystems = _transferInMerger.GetFrozenDictionary();

        // 已登记的实体换成新程序集里的 Update 系统（热重载），系统被卸载的直接去掉。
        // 重载前就存在、原来没有 Update 系统的实体不会补登记。
        var updates = _updates;
        var write = 0;

        for (var read = 0; read < updates.Count; read++)
        {
            var entity = updates[read].Entity;

            if (entity.PeerId == updates[read].PeerId && _updateSystems.TryGetValue(entity.Factory.TypeHandle, out var system))
            {
                updates[write++] = new UpdateEntry(entity, system);
            }
        }

        updates.RemoveRange(write, updates.Count - write);
    }

    internal void Close()
    {
        AssemblyLifecycle.Remove(this);
        _updates.Clear();
    }

    #endregion

    /// <summary>
    /// 执行实体的 Awake 系统（反序列化出来的实体执行 Deserialize 系统），并在它有 Update 系统时登记到 Update 列表。
    /// </summary>
    internal void Start(Entity entity, bool deserialized = false)
    {
        var typeHandle = entity.Factory.TypeHandle;

        if ((deserialized ? _deserializeSystems : _awakeSystems).TryGetValue(typeHandle, out var system))
        {
            try
            {
                system.Invoke(entity);
            }
            catch (Exception e)
            {
                Log.Error($"{entity.Factory.TypeName} {(deserialized ? "Deserialize" : "Awake")} Error {e}");
            }

            // 系统里把自己销毁了。
            if (entity.IsDisposed)
            {
                return;
            }
        }

        if (_updateSystems.TryGetValue(typeHandle, out var updateSystem))
        {
            _updates.Add(new UpdateEntry(entity, updateSystem));
        }
    }

    internal void Destroy(Entity entity)
    {
        if (!_destroySystems.TryGetValue(entity.Factory.TypeHandle, out var destroySystem))
        {
            return;
        }

        try
        {
            destroySystem.Invoke(entity);
        }
        catch (Exception e)
        {
            Log.Error($"{entity.Factory.TypeName} Destroy Error {e}");
        }
    }

    /// <summary>
    /// 执行实体的 TransferOut 系统并等它完成。Terminus 传送时会对绑定的实体自动调用；自己实现传送时可以直接调用。
    /// </summary>
    public FTask TransferOut(Entity entity) => InvokeAsync(_transferOutSystems, entity, "TransferOut");

    /// <summary>
    /// 执行实体的 TransferIn 系统并等它完成。
    /// </summary>
    public FTask TransferIn(Entity entity) => InvokeAsync(_transferInSystems, entity, "TransferIn");

    private static async FTask InvokeAsync(RuntimeTypeHandleFrozenDictionary<IEntitySystem> systems, Entity entity, string name)
    {
        if (entity == null || entity.IsDisposed || !systems.TryGetValue(entity.Factory.TypeHandle, out var system))
        {
            return;
        }

        try
        {
            await ((IAsyncEntitySystem)system).InvokeAsync(entity);
        }
        catch (Exception e)
        {
            Log.Error($"{entity.Factory.TypeName} {name} Error {e}");
        }
    }

    internal void Update()
    {
        var updates = _updates;
        // 只跑这一帧开始时已经登记的实体；Update 过程中新登记的排在后面，下一帧才开始执行。
        var count = updates.Count;
        var write = 0;

        for (var read = 0; read < count; read++)
        {
            var entry = updates[read];

            // 已经销毁的实体不再保留，后面的往前补位，顺序不变。
            if (entry.Entity.PeerId != entry.PeerId)
            {
                continue;
            }

            try
            {
                entry.System.Invoke(entry.Entity);
            }
            catch (Exception e)
            {
                Log.Error($"{entry.Entity.Factory.TypeName} Update Error {e}");
            }

            if (write != read)
            {
                updates[write] = entry;
            }

            write++;
        }

        if (write != count)
        {
            // 同时把这一帧新登记的实体整体前移。
            updates.RemoveRange(write, count - write);
        }
    }
}
