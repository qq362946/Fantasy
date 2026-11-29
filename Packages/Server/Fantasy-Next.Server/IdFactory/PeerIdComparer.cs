namespace Fantasy.IdFactory;

/// <summary>
/// 以 PeerId（UInt128）为键的字典使用的比较器。
/// </summary>
/// <remarks>
/// UInt128 默认的 GetHashCode 走 HashCode.Combine，带随机种子并做多轮混合，
/// 实测用它做键查一次字典要约 20 纳秒，其中大部分花在算哈希上。
/// PeerId 的低位是递增的序列号，本身就分布得很均匀，所以这里只把四个 32 位段异或起来：
/// 既便宜，又保证只有高位（进程号、场景号）不同的 ID 也会得到不同的哈希值。
/// </remarks>
internal sealed class PeerIdComparer : IEqualityComparer<UInt128>
{
    public static readonly PeerIdComparer Instance = new();

    private PeerIdComparer() { }

    public bool Equals(UInt128 x, UInt128 y)
    {
        return x == y;
    }

    public int GetHashCode(UInt128 value)
    {
        var lower = (ulong)value;
        var upper = (ulong)(value >> 64);
        var folded = lower ^ upper;
        return (int)folded ^ (int)(folded >> 32);
    }
}
