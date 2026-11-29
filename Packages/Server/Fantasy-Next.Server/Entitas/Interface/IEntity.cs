namespace Fantasy;

public interface IEntity : IDisposable
{
    UInt128 PeerId { get; }
    bool IsDisposed { get; }
}

 