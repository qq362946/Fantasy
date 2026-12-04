using System.Collections.Generic;
using Fantasy.Entitas;

namespace Fantasy
{
    /// <summary>
    /// 实体所归属的根：每个实体都属于一个 Scene，Scene 销毁时它下面的实体全部销毁。
    /// 客户端的 Scene 里没有网络等其他东西，可以随意创建多个。
    /// </summary>
    public sealed class Scene : IComponentHost
    {
        private static long _idGenerator;

        private ComponentRoot _componentRoot;
        private readonly Dictionary<long, Entity> _entities = new Dictionary<long, Entity>();

        ComponentRoot IComponentHost.GetComponentRoot(bool create) => ComponentRoot.Get(ref _componentRoot, this, create);

        /// <summary>
        /// Scene 的运行时 Id；销毁后为 0。
        /// </summary>
        public long RuntimeId { get; private set; }

        public bool IsDisposed => RuntimeId == 0;

        /// <summary>
        /// 实体系统调度器
        /// </summary>
        public EntitySystemScheduler EntitySystemScheduler { get; private set; }

        private Scene() { }

        // 实体的 Id 和 RuntimeId 都从这里取：进程内唯一、从 1 开始递增（0 表示已销毁）。
        internal static long NextId() => ++_idGenerator;

        /// <summary>
        /// 创建一个 Scene。运行时由 <see cref="EntitasRuntime"/> 驱动它的 Update、LateUpdate 和 FixedUpdate。
        /// </summary>
        public static Scene Create()
        {
            var scene = new Scene
            {
                RuntimeId = NextId(),
                EntitySystemScheduler = new EntitySystemScheduler()
            };

            EntitasRuntime.Add(scene);
            return scene;
        }

        /// <summary>
        /// 执行这个 Scene 下全部实体的 Update 系统。运行时会自动每帧调用；编辑器模式（比如 EditMode 测试）下没有驱动，需要自己调用。
        /// </summary>
        public void Update()
        {
            if (!IsDisposed)
            {
                EntitySystemScheduler.Update();
            }
        }

        /// <summary>
        /// 执行这个 Scene 下全部实体的 LateUpdate 系统，调用时机和 <see cref="Update"/> 一样。
        /// </summary>
        public void LateUpdate()
        {
            if (!IsDisposed)
            {
                EntitySystemScheduler.LateUpdate();
            }
        }

        /// <summary>
        /// 执行这个 Scene 下全部实体的 FixedUpdate 系统，调用时机和 <see cref="Update"/> 一样。
        /// </summary>
        public void FixedUpdate()
        {
            if (!IsDisposed)
            {
                EntitySystemScheduler.FixedUpdate();
            }
        }

        // 这个 Scene 下存活的全部实体（包括组件），给编辑器面板用。
        internal Dictionary<long, Entity>.ValueCollection Entities => _entities.Values;

        internal void AddEntity(Entity entity) => _entities.Add(entity.RuntimeId, entity);

        internal void RemoveEntity(long runtimeId) => _entities.Remove(runtimeId);

        /// <summary>
        /// 按 RuntimeId 查找这个 Scene 下的实体，没有时返回 null。
        /// </summary>
        public Entity GetEntity(long runtimeId)
        {
            return _entities.TryGetValue(runtimeId, out var entity) ? entity : null;
        }

        /// <summary>
        /// 按 RuntimeId 查找这个 Scene 下的实体；不存在或类型不是 T 时返回 null。
        /// </summary>
        public T GetEntity<T>(long runtimeId) where T : Entity => GetEntity(runtimeId) as T;

        /// <summary>
        /// 销毁 Scene 和它下面的全部实体。
        /// </summary>
        public void Dispose()
        {
            if (IsDisposed)
            {
                return;
            }

            // 先销毁挂在 Scene 上的组件：这时其他实体还在。
            _componentRoot?.Dispose();
            _componentRoot = null;

            if (_entities.Count > 0)
            {
                // 实体销毁时会把自己从表里移除，所以遍历一份拷贝；父实体销毁时带走的子实体，轮到时已经销毁，Dispose 直接返回。
                foreach (var entity in new List<Entity>(_entities.Values))
                {
                    entity.Dispose();
                }

                _entities.Clear();
            }

            EntitasRuntime.Remove(this);
            EntitySystemScheduler.Close();
            RuntimeId = 0;
        }
    }
}
