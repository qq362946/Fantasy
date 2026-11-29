using Fantasy.IdFactory;

namespace Fantasy;

public sealed partial class Scene
{
    /// <summary>
    /// Entity实体Id的生成器
    /// </summary>
    public EntityIdFactory EntityIdFactory { get; private set; }
    
    /// <summary>
    /// Entity实体PeerId的生成器
    /// </summary>
    public PeerIdFactory PeerIdFactory { get; private set; }
    
    /// <summary>
    /// 当前 Scene 下创建的 Entity
    /// 为了方便使用，也包括当前 Scene。
    /// </summary>
    private readonly Dictionary<UInt128, IEntity> _entities = new Dictionary<UInt128, IEntity>(PeerIdComparer.Instance);
    
    /// <summary>
    /// 添加一个实体到当前Scene下
    /// </summary>
    /// <param name="entity"></param>
    public void AddEntity(IEntity entity)
    {
        _entities.Add(entity.PeerId, entity);
    }
    
    /// <summary>
    /// 根据address查询一个实体
    /// </summary>
    /// <param name="peerId">实体的peerId</param>
    /// <returns>返回的实体</returns>
    public IEntity GetEntity(UInt128 peerId)
    {
        return _entities.GetValueOrDefault(peerId);
    }
    
    /// <summary>
    /// 根据address查询一个实体
    /// </summary>
    /// <param name="peerId">实体的peerId</param>
    /// <returns>返回的实体</returns>
    public T GetEntity<T>(UInt128 peerId) where T : IEntity
    {
        if (!_entities.TryGetValue(peerId, out var entity))
        {
            return default;
        }
        
        return (T)entity;
    }
    
    /// <summary>
    /// 根据address查询一个实体
    /// </summary>
    /// <param name="peerId">实体的peerId</param>
    /// <param name="entity">实体实例</param>
    /// <returns>返回一个bool值来提示是否查找到这个实体</returns>
    public bool TryGetEntity(UInt128 peerId, out IEntity entity)
    {
        return _entities.TryGetValue(peerId, out entity);
    }

    /// <summary>
    /// 根据address查询一个实体
    /// </summary>
    /// <param name="peerId">实体的peerId</param>
    /// <param name="entity">实体实例</param>
    /// <typeparam name="T">要查询实体的泛型类型</typeparam>
    /// <returns>返回一个bool值来提示是否查找到这个实体</returns>
    public bool TryGetEntity<T>(UInt128 peerId, out T entity) where T : IEntity
    {
        if (_entities.TryGetValue(peerId, out var getEntity))
        {
            entity = (T)getEntity;
            return true;
        }

        entity = default;
        return false;
    }

    /// <summary>
    /// 删除一个实体，仅是删除不会指定实体的销毁方法
    /// </summary>
    /// <param name="peerId">实体的peerId</param>
    /// <param name="isDispose">是否执行实体的Dispose方法</param>
    /// <returns>返回一个bool值来提示是否删除了这个实体</returns>
    public bool RemoveEntity(UInt128 peerId, bool isDispose)
    {
        if (!_entities.Remove(peerId, out var entity))
        {
            return false;
        }

        // 被移除的如果是某个 Terminus 关联的实体，Terminus 要随之关闭。
        TerminusScheduler?.OnEntityRemoved(entity);

        if (isDispose)
        {
            entity.Dispose();
        }
        
        return true;
    }

    /// <summary>
    /// 删除一个实体，仅是删除不会指定实体的销毁方法
    /// </summary>
    /// <param name="entity">实体实例</param>
    /// <param name="isDispose">是否执行实体的Dispose方法</param>
    /// <returns>返回一个bool值来提示是否删除了这个实体</returns>
    public bool RemoveEntity(IEntity entity, bool isDispose)
    {
        var peerId = entity.PeerId;

        if (!_entities.Remove(peerId))
        {
            return false;
        }

        TerminusScheduler?.OnEntityRemoved(entity);
        
        if (isDispose)
        {
            entity.Dispose();
        }
        
        return true;
    }
}