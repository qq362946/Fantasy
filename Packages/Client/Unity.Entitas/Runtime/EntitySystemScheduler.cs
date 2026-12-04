using System;
using System.Collections.Generic;
using Fantasy.DataStructure.Dictionary;
using Fantasy.Entitas;

namespace Fantasy.Entitas
{
    /// <summary>
    /// 源码生成器为每个程序集生成一个实现：这个程序集里的全部实体系统和实体类型。
    /// </summary>
    public interface IEntitySystemRegistrar
    {
        /// <summary>
        /// 程序集的标识：同一个程序集重新注册（热重载）时替换掉旧的。
        /// </summary>
        long AssemblyId { get; }

        /// <summary>
        /// 每个系统处理的实体类型，和 <see cref="Systems"/> 按下标一一对应。
        /// </summary>
        RuntimeTypeHandle[] EntityTypeHandles();

        IEntitySystem[] Systems();

        /// <summary>
        /// 这个程序集里全部可以创建的实体类型。
        /// </summary>
        EntityFactory[] Factories();
    }

    /// <summary>
    /// 全部已注册的程序集。生成的注册器在启动时自动登记到这里（RuntimeInitializeOnLoadMethod），
    /// 之后才加载的程序集（比如 HybridCLR 热更）要手动调用生成的 <c>XXX_EntitySystemRegistrar.Register()</c>。
    /// </summary>
    public static class EntitySystemRegistry
    {
        private static readonly Dictionary<long, IEntitySystemRegistrar> Registrars = new Dictionary<long, IEntitySystemRegistrar>();
        private static readonly List<EntitySystemScheduler> Schedulers = new List<EntitySystemScheduler>();

        public static void Register(IEntitySystemRegistrar registrar)
        {
            var assemblyId = registrar.AssemblyId;

            if (Registrars.TryGetValue(assemblyId, out var old))
            {
                foreach (var factory in old.Factories())
                {
                    EntityFactory.Unregister(factory);
                }
            }

            Registrars[assemblyId] = registrar;

            // 新注册器构造时已经登记过一次；上面注销旧版本时，同一个类型（没有重新加载程序集的情况）会被一起移除，所以再登记一遍。
            foreach (var factory in registrar.Factories())
            {
                EntityFactory.Register(factory);
            }

            foreach (var scheduler in Schedulers)
            {
                scheduler.Load(registrar);
            }
        }

        /// <summary>
        /// 卸载程序集之前调用，否则这里会一直引用它里面的类型。
        /// </summary>
        public static void Unregister(long assemblyId)
        {
            if (!Registrars.Remove(assemblyId, out var registrar))
            {
                return;
            }

            foreach (var factory in registrar.Factories())
            {
                EntityFactory.Unregister(factory);
            }

            foreach (var scheduler in Schedulers)
            {
                scheduler.Unload(assemblyId);
            }
        }

        internal static void Add(EntitySystemScheduler scheduler)
        {
            Schedulers.Add(scheduler);

            foreach (var registrar in Registrars.Values)
            {
                scheduler.Load(registrar);
            }
        }

        internal static void Remove(EntitySystemScheduler scheduler) => Schedulers.Remove(scheduler);
    }
}

namespace Fantasy
{
    /// <summary>
    /// 实体生命周期系统的调度器：按实体类型找到 Awake / Update / LateUpdate / FixedUpdate / Destroy 系统并执行。
    /// </summary>
    public sealed class EntitySystemScheduler
    {
        private readonly struct UpdateEntry
        {
            public readonly Entity Entity;
            // 登记时的 RuntimeId。实体销毁（或被对象池复用）后 RuntimeId 会变，据此判断这一条已经失效。
            public readonly long RuntimeId;
            public readonly IEntitySystem System;

            public UpdateEntry(Entity entity, IEntitySystem system)
            {
                Entity = entity;
                RuntimeId = entity.RuntimeId;
                System = system;
            }
        }

        private RuntimeTypeHandleFrozenDictionary<IEntitySystem> _awakeSystems;
        private RuntimeTypeHandleFrozenDictionary<IEntitySystem> _updateSystems;
        private RuntimeTypeHandleFrozenDictionary<IEntitySystem> _lateUpdateSystems;
        private RuntimeTypeHandleFrozenDictionary<IEntitySystem> _fixedUpdateSystems;
        private RuntimeTypeHandleFrozenDictionary<IEntitySystem> _destroySystems;

        private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> _awakeMerger = new TypeHandleMergerFrozenDictionary<IEntitySystem>();
        private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> _updateMerger = new TypeHandleMergerFrozenDictionary<IEntitySystem>();
        private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> _lateUpdateMerger = new TypeHandleMergerFrozenDictionary<IEntitySystem>();
        private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> _fixedUpdateMerger = new TypeHandleMergerFrozenDictionary<IEntitySystem>();
        private readonly TypeHandleMergerFrozenDictionary<IEntitySystem> _destroyMerger = new TypeHandleMergerFrozenDictionary<IEntitySystem>();

        // 直接存实体引用和系统，Update 时不用再按 Id 回 Scene 查实体。
        private readonly List<UpdateEntry> _updates = new List<UpdateEntry>();
        private readonly List<UpdateEntry> _lateUpdates = new List<UpdateEntry>();
        private readonly List<UpdateEntry> _fixedUpdates = new List<UpdateEntry>();

        internal EntitySystemScheduler()
        {
            // 还没有注册任何程序集时也可以创建、销毁实体（没有系统，直接返回）。
            Refresh();
            EntitySystemRegistry.Add(this);
        }

        internal void Load(IEntitySystemRegistrar registrar)
        {
            var assemblyId = registrar.AssemblyId;
            var typeHandles = registrar.EntityTypeHandles();
            var systems = registrar.Systems();

            Merge<IAwakeSystem>(_awakeMerger, assemblyId, typeHandles, systems);
            Merge<IUpdateSystem>(_updateMerger, assemblyId, typeHandles, systems);
            Merge<ILateUpdateSystem>(_lateUpdateMerger, assemblyId, typeHandles, systems);
            Merge<IFixedUpdateSystem>(_fixedUpdateMerger, assemblyId, typeHandles, systems);
            Merge<IDestroySystem>(_destroyMerger, assemblyId, typeHandles, systems);
            Refresh();
        }

        internal void Unload(long assemblyId)
        {
            _awakeMerger.Remove(assemblyId);
            _updateMerger.Remove(assemblyId);
            _lateUpdateMerger.Remove(assemblyId);
            _fixedUpdateMerger.Remove(assemblyId);
            _destroyMerger.Remove(assemblyId);
            Refresh();
        }

        private static void Merge<TSystem>(TypeHandleMergerFrozenDictionary<IEntitySystem> merger, long assemblyId, RuntimeTypeHandle[] typeHandles, IEntitySystem[] systems)
        {
            var keys = new List<RuntimeTypeHandle>();
            var values = new List<IEntitySystem>();

            for (var index = 0; index < systems.Length; index++)
            {
                if (systems[index] is TSystem)
                {
                    keys.Add(typeHandles[index]);
                    values.Add(systems[index]);
                }
            }

            if (keys.Count > 0)
            {
                merger.Add(assemblyId, keys.ToArray(), values.ToArray());
            }
            else
            {
                merger.Remove(assemblyId);
            }
        }

        private void Refresh()
        {
            _awakeSystems = _awakeMerger.GetFrozenDictionary();
            _updateSystems = _updateMerger.GetFrozenDictionary();
            _lateUpdateSystems = _lateUpdateMerger.GetFrozenDictionary();
            _fixedUpdateSystems = _fixedUpdateMerger.GetFrozenDictionary();
            _destroySystems = _destroyMerger.GetFrozenDictionary();

            Rebind(_updates, _updateSystems);
            Rebind(_lateUpdates, _lateUpdateSystems);
            Rebind(_fixedUpdates, _fixedUpdateSystems);
        }

        // 已登记的实体换成新程序集里的系统（热重载），系统被卸载的直接去掉。
        // 重载前就存在、原来没有对应系统的实体不会补登记。
        private static void Rebind(List<UpdateEntry> updates, RuntimeTypeHandleFrozenDictionary<IEntitySystem> systems)
        {
            var write = 0;

            for (var read = 0; read < updates.Count; read++)
            {
                var entity = updates[read].Entity;

                if (entity.RuntimeId == updates[read].RuntimeId && systems.TryGetValue(entity.Factory.TypeHandle, out var system))
                {
                    updates[write++] = new UpdateEntry(entity, system);
                }
            }

            updates.RemoveRange(write, updates.Count - write);
        }

        internal void Close()
        {
            EntitySystemRegistry.Remove(this);
            _updates.Clear();
            _lateUpdates.Clear();
            _fixedUpdates.Clear();
        }

        /// <summary>
        /// 执行实体的 Awake 系统，并在它有 Update / LateUpdate / FixedUpdate 系统时登记到对应的列表。
        /// </summary>
        internal void Start(Entity entity)
        {
            var typeHandle = entity.Factory.TypeHandle;

            if (_awakeSystems.TryGetValue(typeHandle, out var system))
            {
                try
                {
                    system.Invoke(entity);
                }
                catch (Exception e)
                {
                    Log.Error($"{entity.Factory.TypeName} Awake Error {e}");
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

            if (_lateUpdateSystems.TryGetValue(typeHandle, out var lateUpdateSystem))
            {
                _lateUpdates.Add(new UpdateEntry(entity, lateUpdateSystem));
            }

            if (_fixedUpdateSystems.TryGetValue(typeHandle, out var fixedUpdateSystem))
            {
                _fixedUpdates.Add(new UpdateEntry(entity, fixedUpdateSystem));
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

        internal void Update() => Run(_updates, "Update");

        internal void LateUpdate() => Run(_lateUpdates, "LateUpdate");

        internal void FixedUpdate() => Run(_fixedUpdates, "FixedUpdate");

        private static void Run(List<UpdateEntry> updates, string name)
        {
            // 只跑这一次开始时已经登记的实体；执行过程中新登记的排在后面，下一次才开始执行。
            var count = updates.Count;
            var write = 0;

            for (var read = 0; read < count; read++)
            {
                var entry = updates[read];

                // 已经销毁的实体不再保留，后面的往前补位，顺序不变。
                if (entry.Entity.RuntimeId != entry.RuntimeId)
                {
                    continue;
                }

                try
                {
                    entry.System.Invoke(entry.Entity);
                }
                catch (Exception e)
                {
                    Log.Error($"{entry.Entity.Factory.TypeName} {name} Error {e}");
                }

                // 系统里把 Scene 销毁了：列表已经清空，不能再往里写。
                if (updates.Count < count)
                {
                    return;
                }

                if (write != read)
                {
                    updates[write] = entry;
                }

                write++;
            }

            if (write != count)
            {
                // 同时把这一次新登记的实体整体前移。
                updates.RemoveRange(write, count - write);
            }
        }
    }
}
