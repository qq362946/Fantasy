// ReSharper disable StaticMemberInGenericType
namespace Fantasy.EventAwaiter;

/// <summary>
/// 给每个事件类型分配一个从 0 开始的编号，调度器用它直接索引数组，省掉字典查找
/// </summary>
internal static class EventAwaiterTypeId
{
    private static int _count;
    internal static int Next() => Interlocked.Increment(ref _count) - 1;
}

internal static class EventAwaiterTypeId<T> where T : struct
{
    internal static readonly int Value = EventAwaiterTypeId.Next();
}

internal interface IEventAwaiterQueue
{
    /// <summary>
    /// 以 Destroy 结果唤醒队列里的所有等待者
    /// </summary>
    void Destroy();
}

/// <summary>
/// 一个事件类型的等待队列：侵入式双向链表，入队、移除都是 O(1)，按注册顺序唤醒
/// </summary>
internal sealed class EventAwaiterQueue<T> : IEventAwaiterQueue where T : struct
{
    private EventAwaiterCallback<T> _head;
    private EventAwaiterCallback<T> _tail;

    public void Add(EventAwaiterCallback<T> callback)
    {
        callback.Prev = _tail;
        callback.Next = null;

        if (_tail == null)
        {
            _head = callback;
        }
        else
        {
            _tail.Next = callback;
        }

        _tail = callback;
    }

    public void Remove(EventAwaiterCallback<T> callback)
    {
        var prev = callback.Prev;
        var next = callback.Next;

        if (prev == null)
        {
            _head = next;
        }
        else
        {
            prev.Next = next;
        }

        if (next == null)
        {
            _tail = prev;
        }
        else
        {
            next.Prev = prev;
        }

        callback.Prev = null;
        callback.Next = null;
    }

    /// <summary>
    /// 用同一个结果完成当前队列里的所有等待者
    /// </summary>
    public void Complete(EventAwaiterResult<T> result)
    {
        var node = _head;

        if (node == null)
        {
            return;
        }

        // 先整条摘下：续体里重入 Wait<T>() 注册的等待者进入新队列，等下一次通知。
        _head = null;
        _tail = null;

        // 第一遍：全部标记为已摘下。
        // 否则续体里取消本批中尚未轮到的等待者，会把它归还到池并被重入的 Wait<T>() 复用，从而收到本次结果。
        for (var current = node; current != null; current = current.Next)
        {
            current.Detach();
        }

        // 第二遍：逐个完成。
        while (node != null)
        {
            // 必须先取 Next：完成后该节点可能已被续体重新租走并挂进新队列。
            var next = node.Next;
            node.Prev = null;
            node.Next = null;

            try
            {
                node.Finish(result);
            }
            catch (Exception e)
            {
                // 一个等待者的续体异常不能阻断其他等待者。
                Log.Error(e);
            }

            node = next;
        }
    }

    public void Destroy()
    {
        Complete(EventAwaiterResult<T>.CreateDestroyResult());
    }
}
