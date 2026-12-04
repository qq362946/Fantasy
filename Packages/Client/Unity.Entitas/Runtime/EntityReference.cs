namespace Fantasy
{
    /// <summary>
    /// 对实体的安全引用：实体销毁（包括被对象池复用）后自动失效，取出来是 null。
    /// </summary>
    public struct EntityReference<T> where T : IEntity
    {
        private T _entity;
        private long _runtimeId;

        private EntityReference(T t)
        {
            // 已销毁的实体 RuntimeId 是 0，不拦住的话会和 _runtimeId 的 0 相等，被当成有效引用。
            if (t == null || t.IsDisposed)
            {
                _entity = default(T);
                _runtimeId = 0;
                return;
            }

            _entity = t;
            _runtimeId = t.RuntimeId;
        }

        /// <summary>
        /// 获取实体引用
        /// </summary>
        public T Value => IsValid ? _entity : default(T);

        /// <summary>
        /// 检查引用是否有效
        /// </summary>
        public bool IsValid => _entity != null && _entity.RuntimeId == _runtimeId;

        /// <summary>
        /// 清空实体引用，用于对象池回收时重置
        /// </summary>
        public void Clear()
        {
            _entity = default(T);
            _runtimeId = 0;
        }

        public static implicit operator EntityReference<T>(T t)
        {
            return new EntityReference<T>(t);
        }

        /// <summary>
        /// 当实体已经被销毁过会返回 null
        /// </summary>
        public static implicit operator T(EntityReference<T> v)
        {
            return v.Value;
        }
    }
}
