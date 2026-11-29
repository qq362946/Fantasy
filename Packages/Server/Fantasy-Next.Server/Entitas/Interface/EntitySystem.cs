using Fantasy.Tasks;

namespace Fantasy.Entitas;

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

public interface IDestroySystem : IEntitySystem { }

public interface IDeserializeSystem : IEntitySystem { }

/// <summary>
/// 异步的实体系统：调用方要等它执行完才继续。
/// </summary>
public interface IAsyncEntitySystem : IEntitySystem
{
    FTask InvokeAsync(Entity entity);
}

public interface ITransferOutSystem : IAsyncEntitySystem { }

public interface ITransferInSystem : IAsyncEntitySystem { }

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
/// 反序列化出来的实体通过 Deserialize(scene) 接入 Scene 后执行一次，代替 Awake。
/// 此时整棵实体树都已经接入 Scene；子组件的 DeserializeSystem 先于父实体执行。
/// </summary>
public abstract class DeserializeSystem<T> : IDeserializeSystem where T : Entity
{
    protected abstract void Deserialize(T self);

    public void Invoke(Entity entity) => Deserialize((T)entity);
}

/// <summary>
/// 实体销毁时执行一次：此时它的子组件已经销毁、IsDisposed 已经为 true，但 Scene、Id、Parent 还在。
/// </summary>
public abstract class DestroySystem<T> : IDestroySystem where T : Entity
{
    protected abstract void Destroy(T self);

    public void Invoke(Entity entity) => Destroy((T)entity);
}

/// <summary>
/// 实体即将被传送到另一个 Scene 之前执行：Terminus 传送时对它绑定的实体自动调用，发生在 TerminusLifecycle.OnTransferOut 之前。
/// 只对被传送的实体本身执行，不会递归到它的组件。
/// </summary>
public abstract class TransferOutSystem<T> : ITransferOutSystem where T : Entity
{
    protected abstract FTask Out(T self);

    public FTask InvokeAsync(Entity entity) => Out((T)entity);

    void IEntitySystem.Invoke(Entity entity) => Out((T)entity).Coroutine();
}

/// <summary>
/// 实体传送到新 Scene 之后执行：Terminus 传送时对 TerminusLifecycle.OnTransferIn 里绑定的实体自动调用。
/// 只对被传送的实体本身执行，不会递归到它的组件。
/// </summary>
public abstract class TransferInSystem<T> : ITransferInSystem where T : Entity
{
    protected abstract FTask In(T self);

    public FTask InvokeAsync(Entity entity) => In((T)entity);

    void IEntitySystem.Invoke(Entity entity) => In((T)entity).Coroutine();
}
