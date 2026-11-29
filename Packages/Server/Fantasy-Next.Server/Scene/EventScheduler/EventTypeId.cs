// ReSharper disable StaticMemberInGenericType
namespace Fantasy;

/// <summary>
/// 给每个事件数据类型分配一个从 0 开始的编号，EventScheduler 用它直接索引处理器缓存数组，省掉字典查找。
/// 编号是全进程共用的静态数据，多个 Scene 线程可能同时首次使用不同的类型，所以用 Interlocked。
/// 每个类型整个进程生命周期只分配一次，不在发布事件的热路径上。
/// </summary>
internal static class EventTypeId
{
    private static int _count;
    internal static int Next() => Interlocked.Increment(ref _count) - 1;
}

internal static class EventTypeId<T>
{
    internal static readonly int Value = EventTypeId.Next();
}
