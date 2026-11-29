using System.Runtime.CompilerServices;
using Fantasy.Tasks;

namespace Fantasy;

public static class EventSchedulerHelper
{
    /// <summary>
    /// 发布同步事件
    /// </summary>
    /// <param name="scene"></param>
    /// <param name="eventData">事件数据类型（值类型）</param>
    /// <typeparam name="TEventData">事件数据</typeparam>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Publish<TEventData>(this Scene scene, TEventData eventData) where TEventData : struct
    {
        scene.EventScheduler.Publish(eventData);
    }

    /// <summary>
    /// 发布同步事件
    /// </summary>
    /// <typeparam name="TEventData">事件数据类型（Entity类型）</typeparam>
    /// <param name="scene"></param>
    /// <param name="eventData">事件数据</param>
    /// <param name="isDisposed">事件处理完成后是否自动销毁Entity</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Publish<TEventData>(this Scene scene, TEventData eventData, bool isDisposed) where TEventData : IEntity
    {
        scene.EventScheduler.Publish(eventData,isDisposed);
    }

    /// <summary>
    /// 发布异步事件
    /// </summary>
    /// <typeparam name="TEventData">事件数据类型（值类型）</typeparam>
    /// <param name="scene"></param>
    /// <param name="eventData">事件数据</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FTask PublishAsync<TEventData>(this Scene scene, TEventData eventData) where TEventData : struct
    {
        return scene.EventScheduler.PublishAsync(eventData);
    }

    /// <summary>
    /// 发布异步事件
    /// </summary>
    /// <typeparam name="TEventData">事件数据类型（Entity类型）</typeparam>
    /// <param name="scene"></param>
    /// <param name="eventData">事件数据</param>
    /// <param name="isDisposed">事件处理完成后是否自动销毁Entity</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static FTask PublishAsync<TEventData>(this Scene scene, TEventData eventData, bool isDisposed) where TEventData : IEntity
    {
        return scene.EventScheduler.PublishAsync(eventData,isDisposed);
    }
}