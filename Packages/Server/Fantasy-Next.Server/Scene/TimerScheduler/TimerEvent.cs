namespace Fantasy.Timer;

internal interface ITimerEvent
{
    /// <summary>
    /// 清空数据并归还对象池
    /// </summary>
    void Recycle();
}

/// <summary>
/// 到期时发布事件的定时器回调（池化对象），供 OnceTimer&lt;T&gt; / OnceTillTimer&lt;T&gt; / RepeatedTimer&lt;T&gt; 使用。
/// 事件数据存在字段里，两个委托在构造时创建一次，对象池复用时不再分配。
/// </summary>
internal sealed class TimerEvent<T> : ITimerEvent, IObjectPool where T : struct
{
    /// <summary>
    /// 一次性定时器的回调：触发后自动归还
    /// </summary>
    public readonly Action OnOnce;
    /// <summary>
    /// 重复定时器的回调：一直持有，直到定时器被 Remove
    /// </summary>
    public readonly Action OnRepeated;

    private T _eventData;
    private Scene _scene;

    public bool IsRented { get; set; }

    public TimerEvent()
    {
        OnOnce = PublishOnce;
        OnRepeated = Publish;
    }

    public TimerEvent<T> Initialize(Scene scene, T eventData)
    {
        _scene = scene;
        _eventData = eventData;
        return this;
    }

    private void PublishOnce()
    {
        // 先归还再发布：事件处理器里可能立刻再排一个定时器并租到本对象，所以先把数据取出来。
        var scene = _scene;
        var eventData = _eventData;
        Recycle();
        scene.EventScheduler.Publish(eventData);
    }

    private void Publish()
    {
        _scene.EventScheduler.Publish(_eventData);
    }

    public void Recycle()
    {
        _scene = null;
        _eventData = default;
        ObjectPool<TimerEvent<T>>.Return(this);
    }
}