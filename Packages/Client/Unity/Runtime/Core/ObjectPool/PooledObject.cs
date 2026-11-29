using System;

namespace Fantasy
{
    public readonly struct PooledObject<T> : IDisposable where T : class, IObjectPool, new()
    {
        private readonly T value;

        public PooledObject(T value)
        {
            this.value = value;
        }

        void IDisposable.Dispose()
        {
            ObjectPool<T>.Return(value);
        }
    }
}