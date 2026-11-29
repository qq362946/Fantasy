namespace Fantasy
{
    public readonly struct PooledObject<T>(T value) : IDisposable where T : class, IObjectPool, new()
    {
        void IDisposable.Dispose()
        {
            ObjectPool<T>.Return(value);
        }
    }
}