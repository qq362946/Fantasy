namespace Fantasy.Assembly;

/// <summary>
/// 事件系统注册器接口
/// 由 Source Generator 自动生成实现类，用于在程序集加载时注册事件系统
/// 负责管理同步事件（EventSystem）和异步事件（AsyncEventSystem）的注册
/// </summary>
public interface IEventRegistrar : ISourceGenerator
{
    RuntimeTypeHandle[] EventTypeHandles();
    RuntimeTypeHandle[] AsyncEventTypeHandles();
    IEvent[] Events();
    IEvent[] AsyncEvents();
    int[] GetAsyncSceneIndices(string scene);
}