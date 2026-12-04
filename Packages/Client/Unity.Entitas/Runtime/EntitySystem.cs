using System;

namespace Fantasy
{
    public interface IEntity : IDisposable
    {
        long RuntimeId { get; }
        bool IsDisposed { get; }
    }
}

namespace Fantasy.Entitas
{
    /// <summary>
    /// 标在实体系统类（AwakeSystem&lt;T&gt;、UpdateSystem&lt;T&gt;、LateUpdateSystem&lt;T&gt;、FixedUpdateSystem&lt;T&gt;、DestroySystem&lt;T&gt;）上，源码生成器据此注册这个系统，没标的系统不会执行。
    /// 实体类本身不需要标：继承 <see cref="Entity"/> 就会被自动发现。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class EntityAttribute : Attribute { }

    /// <summary>
    /// 实体的生命周期系统。实现类要标注 <see cref="EntityAttribute"/> 才会被注册；
    /// 每个系统只对类型完全等于 T 的实体生效，不会作用到 T 的子类。
    /// </summary>
    public interface IEntitySystem
    {
        void Invoke(Entity entity);
    }

    public interface IAwakeSystem : IEntitySystem { }

    public interface IUpdateSystem : IEntitySystem { }

    public interface ILateUpdateSystem : IEntitySystem { }

    public interface IFixedUpdateSystem : IEntitySystem { }

    public interface IDestroySystem : IEntitySystem { }

    /// <summary>
    /// 实体创建完成（组件已经挂到父实体上）后执行一次。
    /// </summary>
    public abstract class AwakeSystem<T> : IAwakeSystem where T : Entity
    {
        protected abstract void Awake(T self);

        public void Invoke(Entity entity) => Awake((T)entity);
    }

    /// <summary>
    /// 实体存活期间，Scene 每次 Update 执行一次。
    /// </summary>
    public abstract class UpdateSystem<T> : IUpdateSystem where T : Entity
    {
        protected abstract void Update(T self);

        public void Invoke(Entity entity) => Update((T)entity);
    }

    /// <summary>
    /// 实体存活期间，Scene 每次 LateUpdate 执行一次：在这一帧全部 Update 之后（对应 Unity 的 LateUpdate）。
    /// </summary>
    public abstract class LateUpdateSystem<T> : ILateUpdateSystem where T : Entity
    {
        protected abstract void LateUpdate(T self);

        public void Invoke(Entity entity) => LateUpdate((T)entity);
    }

    /// <summary>
    /// 实体存活期间，Scene 每次 FixedUpdate 执行一次：固定时间步长（对应 Unity 的 FixedUpdate），一帧里可能执行零次或多次。
    /// </summary>
    public abstract class FixedUpdateSystem<T> : IFixedUpdateSystem where T : Entity
    {
        protected abstract void FixedUpdate(T self);

        public void Invoke(Entity entity) => FixedUpdate((T)entity);
    }

    /// <summary>
    /// 实体销毁时执行一次：此时它的子组件已经销毁、IsDisposed 已经为 true，但 Scene、Id、Parent 还在。
    /// </summary>
    public abstract class DestroySystem<T> : IDestroySystem where T : Entity
    {
        protected abstract void Destroy(T self);

        public void Invoke(Entity entity) => Destroy((T)entity);
    }
}
