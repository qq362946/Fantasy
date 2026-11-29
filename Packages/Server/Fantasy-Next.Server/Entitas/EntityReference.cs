namespace Fantasy;

public struct EntityReference<T> where T : IEntity
{
    private T _entity;
    private UInt128 _runTimeId;
    
    private EntityReference(T t)
    {
        // 已销毁的实体 PeerId 是 0，不拦住的话会和 _runTimeId 的 0 相等，被当成有效引用。
        if (t == null || t.IsDisposed)
        {
            _entity = default(T);
            _runTimeId = 0;
            return;
        }
            
        _entity = t;
        _runTimeId = t.PeerId;
    }
    
    /// <summary>
    /// 获取实体引用
    /// </summary>
    public T Value => _entity?.PeerId != _runTimeId ? default(T) : _entity;

    /// <summary>
    /// 检查引用是否有效
    /// </summary>
    public bool IsValid => _entity != null && _entity.PeerId == _runTimeId;

    /// <summary>
    /// 清空实体引用，用于对象池回收时重置
    /// </summary>
    public void Clear()
    {
        _entity = default(T);
        _runTimeId = 0;
    }

    /// <summary>
    /// 将一个实体转换为EntityReference
    /// </summary>
    /// <param name="t">实体泛型类型</param>
    /// <returns>返回一个EntityReference</returns>
    public static implicit operator EntityReference<T>(T t)
    {
        return new EntityReference<T>(t);
    }

    /// <summary>
    /// 将一个EntityReference转换为实体
    /// </summary>
    /// <param name="v">实体泛型类型</param>
    /// <returns>当实体已经被销毁过会返回null</returns>
    public static implicit operator T(EntityReference<T> v)
    {
        if (v._entity == null)
        {
            return default(T);
        }

        if (v._entity.PeerId != v._runTimeId)
        {
            v._entity = default(T);
        }

        return v._entity;
    }
}