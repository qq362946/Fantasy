namespace Fantasy;

public sealed partial class Scene
{
    /// <summary>
    /// 当前实体是否已经被销毁
    /// </summary>
    public bool IsDisposed => PeerId == 0;
    
    public void Dispose()
    {
        throw new NotSupportedException("不能手动销毁 Scene，其生命周期由框架管理。");
    }

    internal async void DisposeAsync(TaskCompletionSource taskCompletionSource = null)
    {
        try
        {
            await DisposeCoreAsync();
            taskCompletionSource?.SetResult();
        }
        catch (Exception exception)
        {
            taskCompletionSource?.SetException(exception);
        }
    }
    
    /// <summary>
    /// 由所属 Scene 的上下文调用，清理资源后关闭上下文，线程在当前回调返回后退出。
    /// 跨线程销毁通过 Process.RemoveScene 投递。
    /// </summary>
    private async Task DisposeCoreAsync()
    {
        if (IsDisposed)
        {
            return;
        }

        // 漫游最先关闭：要通知对端并等它们确认，这时网络、PeerMessenger、定时器都还在工作。
        // 对端不应答时由 PeerMessenger 的调用超时兜底，不会一直等下去。
        // 正在关闭，不再通知业务层 Scene 的上线、下线。
        DiscoveryScheduler.Close();

        // 业务层的收尾最先做：这时网络、定时器、数据库都还在。出错只记日志，关闭照常进行。
        if (_created)
        {
            try
            {
                await SceneLifecycle.Find(this).OnDestroy(this);
            }
            catch (Exception e)
            {
                Log.Error(e);
            }
        }

        await RoamingScheduler.CloseAsync();
        await TerminusScheduler.CloseAsync();

        if (_outerNetwork != null)
        {
            _outerNetwork.Dispose();
            _outerNetwork = null;
        }
        
        if (_innerNetwork != null)
        {
            _innerNetwork.Dispose();
            _innerNetwork = null;
        }

        CloseLocalChannels();

        // 先销毁挂在 Scene 上的组件：这时其他实体和各个调度器都还在。
        _componentRoot?.Dispose();
        _componentRoot = null;

        // 先移除自己
        _entities.Remove(PeerId);
        // 再移除当前 Scene 下的所有 Entity
        if (_entities.Count > 0)
        {
            foreach (var kv in _entities.ToArray())
            {
                kv.Value.Dispose();
            }
            _entities.Clear();
        }
        
        // 实体都销毁了，不会再有存取：关闭数据库连接。
        World?.Dispose();
        World = null;

        await Process.RemoveScene(PeerId, false);
        // 必须完成所有异步清理后再关闭上下文，关闭后不再投递后续操作。
        Scene_ThreadScheduler.Remove(this);
        
        AwaiterScheduler.Close();
        CoroutineLockScheduler.Close();
        PeerMessenger.Close();
        TimerScheduler.Close();
        EventScheduler.Close();
        EntitySystemScheduler.Close();
        MessageDispatcher.Close();
        ProtoBufSerialize.Close();
        
        // 清理掉所有peerSession
        foreach (var peerSession in _peerSessions.ToArray())
        {
            peerSession?.Dispose();
        }
        
        PeerId = 0;
        SceneConfigId = 0;
        SceneType = string.Empty;
        
        EntityIdFactory = null;
        PeerIdFactory = null;
        Context = null;

        if (PeerMessenger != null)
        {
            PeerMessenger.Close();
            PeerMessenger = null;
        }
    }
}