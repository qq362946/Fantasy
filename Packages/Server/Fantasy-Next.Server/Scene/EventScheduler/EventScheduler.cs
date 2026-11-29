using System.Runtime.CompilerServices;
using Fantasy.Assembly;
using Fantasy.Collections;
using Fantasy.DataStructure.Collection;
using Fantasy.DataStructure.Dictionary;
using Fantasy.Tasks;

namespace Fantasy;

public sealed class EventScheduler : IAssemblyLifecycle
{
    private Scene _scene;
    
    private RuntimeTypeHandleFrozenDictionary<List<IEvent>> _events;
    private RuntimeTypeHandleFrozenDictionary<List<IEvent>> _asyncEvents;
        
    private readonly TypeHandleMergerFrozenOneToManyList<IEvent> _eventMerger = new();
    private readonly TypeHandleMergerFrozenOneToManyList<IEvent> _asyncEventMerger = new();
    
    private object[] _handlers = [];
    private object[] _asyncHandlers = [];

    /// <summary>
    /// 构造函数
    /// </summary>
    public EventScheduler()
    {
        // 还没有加载任何程序集时也可以发布事件（没有处理器，直接返回）。
        _events = _eventMerger.GetFrozenDictionary();
        _asyncEvents = _asyncEventMerger.GetFrozenDictionary();
    }

    #region AssemblyManifest
    
    internal async FTask<EventScheduler> Initialize(Scene scene)
    {
        _scene = scene;
        await AssemblyLifecycle.Add(this);
        return this;
    }

    public Task OnLoad(AssemblyManifest assemblyManifest)
    {
        var assemblyManifestId = assemblyManifest.AssemblyManifestId;

        return AssemblyLifecycle.RunOnContext(
            _scene.Context,
            () =>
            {
                var eventSourceGenerator = assemblyManifest.GetSourceGenerator<IEventRegistrar>("EventRegistrar");
                var eventIndices = eventSourceGenerator.GetSceneIndices(_scene.SceneType);

                if (eventIndices.Length > 0)
                {
                    var eventTypeHandles = eventSourceGenerator.EventTypeHandles();
                    var events = eventSourceGenerator.Events();
                    var eventTypeHandleArray = new RuntimeTypeHandle[eventIndices.Length];
                    var eventArray = new IEvent[eventIndices.Length];
                    
                    var index = 0;
                    foreach (var eventIndex in eventIndices)
                    {
                        eventTypeHandleArray[index] = eventTypeHandles[eventIndex];
                        eventArray[index] = events[eventIndex];
                        index++;
                    }

                    _eventMerger.Add(assemblyManifestId, eventTypeHandleArray, eventArray);
                }
                else
                {
                    _eventMerger.Remove(assemblyManifestId);
                }

                _events = _eventMerger.GetFrozenDictionary();
                
                var asyncEventIndices = eventSourceGenerator.GetAsyncSceneIndices(_scene.SceneType);
                
                if (asyncEventIndices.Length > 0)
                {
                    var asyncEventTypeHandles = eventSourceGenerator.AsyncEventTypeHandles();
                    var asyncEvents = eventSourceGenerator.AsyncEvents();
                    var asyncEventTypeHandleArray = new RuntimeTypeHandle[asyncEventIndices.Length];
                    var asyncEventArray = new IEvent[asyncEventIndices.Length];
                    
                    var index = 0;
                    foreach (var eventIndex in asyncEventIndices)
                    {
                        asyncEventTypeHandleArray[index] = asyncEventTypeHandles[eventIndex];
                        asyncEventArray[index] = asyncEvents[eventIndex];
                        index++;
                    }

                    _asyncEventMerger.Add(assemblyManifestId, asyncEventTypeHandleArray, asyncEventArray);
                }
                else
                {
                    _asyncEventMerger.Remove(assemblyManifestId);
                }

                _asyncEvents = _asyncEventMerger.GetFrozenDictionary();
                ClearHandlerCache();
            });
    }

    public Task OnUnload(AssemblyManifest assemblyManifest)
    {
        var assemblyManifestId = assemblyManifest.AssemblyManifestId;
        
        return AssemblyLifecycle.RunOnContext(_scene.Context, () =>
        {
            if (_eventMerger.Remove(assemblyManifestId))
            {
                _events = _eventMerger.GetFrozenDictionary();
            }
            
            if (_asyncEventMerger.Remove(assemblyManifestId))
            {
                _asyncEvents = _asyncEventMerger.GetFrozenDictionary();
            }

            ClearHandlerCache();
        });
    }
    
    internal void Close()
    {
        AssemblyLifecycle.Remove(this);
    }

    #endregion

    #region HandlerCache

    private void ClearHandlerCache()
    {
        _handlers = [];
        _asyncHandlers = [];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private IEvent<TEventData>[] GetHandlers<TEventData>()
    {
        var id = EventTypeId<TEventData>.Value;
        var cache = _handlers;

        if ((uint)id < (uint)cache.Length && cache[id] is { } handlers)
        {
            // 缓存里的数组就是 ResolveHandlers 按这个类型创建的，不需要再做类型检查。
            return Unsafe.As<IEvent<TEventData>[]>(handlers);
        }

        return ResolveHandlers<TEventData>(id);
    }

    private IEvent<TEventData>[] ResolveHandlers<TEventData>(int id)
    {
        var handlers = Array.Empty<IEvent<TEventData>>();

        if (_events.TryGetValue(typeof(TEventData).TypeHandle, out var list) && list.Count > 0)
        {
            handlers = new IEvent<TEventData>[list.Count];

            for (var i = 0; i < handlers.Length; i++)
            {
                handlers[i] = (IEvent<TEventData>)list[i];
            }
        }

        if (id >= _handlers.Length)
        {
            Array.Resize(ref _handlers, id + 1);
        }

        _handlers[id] = handlers;
        return handlers;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private IAsyncEvent<TEventData>[] GetAsyncHandlers<TEventData>()
    {
        var id = EventTypeId<TEventData>.Value;
        var cache = _asyncHandlers;

        if ((uint)id < (uint)cache.Length && cache[id] is { } handlers)
        {
            return Unsafe.As<IAsyncEvent<TEventData>[]>(handlers);
        }

        return ResolveAsyncHandlers<TEventData>(id);
    }

    private IAsyncEvent<TEventData>[] ResolveAsyncHandlers<TEventData>(int id)
    {
        var handlers = Array.Empty<IAsyncEvent<TEventData>>();

        if (_asyncEvents.TryGetValue(typeof(TEventData).TypeHandle, out var list) && list.Count > 0)
        {
            handlers = new IAsyncEvent<TEventData>[list.Count];

            for (var i = 0; i < handlers.Length; i++)
            {
                handlers[i] = (IAsyncEvent<TEventData>)list[i];
            }
        }

        if (id >= _asyncHandlers.Length)
        {
            Array.Resize(ref _asyncHandlers, id + 1);
        }

        _asyncHandlers[id] = handlers;
        return handlers;
    }

    #endregion

    #region Publish

    /// <summary>
    /// 发布同步事件
    /// </summary>
    /// <param name="eventData">事件数据类型（值类型）</param>
    /// <typeparam name="TEventData">事件数据</typeparam>
    public void Publish<TEventData>(TEventData eventData) where TEventData : struct
    {
        var handlers = GetHandlers<TEventData>();

        if (handlers.Length == 1)
        {
            handlers[0].Invoke(eventData);
            return;
        }

        foreach (var handler in handlers)
        {
            try
            {
                handler.Invoke(eventData);
            }
            catch (Exception e)
            {
                Log.Error(e);
            }
        }
    }

    /// <summary>
    /// 发布同步事件
    /// </summary>
    /// <typeparam name="TEventData">事件数据类型（Entity类型）</typeparam>
    /// <param name="eventData">事件数据</param>
    /// <param name="isDisposed">事件处理完成后是否自动销毁Entity</param>
    public void Publish<TEventData>(TEventData eventData, bool isDisposed) where TEventData : IEntity
    {
        try
        {
            var handlers = GetHandlers<TEventData>();

            if (handlers.Length == 1)
            {
                handlers[0].Invoke(eventData);
                return;
            }

            foreach (var handler in handlers)
            {
                try
                {
                    handler.Invoke(eventData);
                }
                catch (Exception e)
                {
                    Log.Error(e);
                }
            }
        }
        finally
        {
            if (isDisposed)
            {
                eventData.Dispose();
            }
        }
    }

    /// <summary>
    /// 发布异步事件
    /// </summary>
    /// <typeparam name="TEventData">事件数据类型（值类型）</typeparam>
    /// <param name="eventData">事件数据</param>
    /// <returns></returns>
    public FTask PublishAsync<TEventData>(TEventData eventData) where TEventData : struct
    {
        var handlers = GetAsyncHandlers<TEventData>();

        // 没有处理器或只有一个时不需要状态机：直接返回已完成的任务，或把处理器自己的任务交给调用方。
        return handlers.Length switch
        {
            0 => CompletedTask(),
            1 => handlers[0].InvokeAsync(eventData),
            _ => PublishAllAsync(handlers, eventData, false)
        };
    }

    /// <summary>
    /// 发布异步事件
    /// </summary>
    /// <typeparam name="TEventData">事件数据类型（Entity类型）</typeparam>
    /// <param name="eventData">事件数据</param>
    /// <param name="isDisposed">事件处理完成后是否自动销毁Entity</param>
    public FTask PublishAsync<TEventData>(TEventData eventData, bool isDisposed) where TEventData : IEntity
    {
        if (isDisposed)
        {
            // 需要在全部处理完之后销毁 Entity，必须等待。
            return PublishAndDisposeAsync(eventData);
        }

        var handlers = GetAsyncHandlers<TEventData>();

        return handlers.Length switch
        {
            0 => CompletedTask(),
            1 => handlers[0].InvokeAsync(eventData),
            _ => PublishAllAsync(handlers, eventData, true)
        };
    }

    private async FTask PublishAndDisposeAsync<TEventData>(TEventData eventData) where TEventData : IEntity
    {
        try
        {
            var handlers = GetAsyncHandlers<TEventData>();

            if (handlers.Length == 1)
            {
                await handlers[0].InvokeAsync(eventData);
            }
            else if (handlers.Length > 1)
            {
                await PublishAllAsync(handlers, eventData, true);
            }
        }
        finally
        {
            eventData.Dispose();
        }
    }

    private static async FTask PublishAllAsync<TEventData>(IAsyncEvent<TEventData>[] handlers, TEventData eventData, bool logInvokeException)
    {
        using (ListPool<FTask>.Rent(out var collection))
        {
            foreach (var handler in handlers)
            {
                if (!logInvokeException)
                {
                    collection.Add(handler.InvokeAsync(eventData));
                    continue;
                }

                try
                {
                    collection.Add(handler.InvokeAsync(eventData));
                }
                catch (Exception e)
                {
                    Log.Error(e);
                }
            }

            await FTask.WaitAll(collection);
        }
    }

    private static FTask CompletedTask()
    {
        var task = FTask.Create();
        task.SetResult();
        return task;
    }

    #endregion
}
