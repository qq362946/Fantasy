using Fantasy.Assembly;
using Fantasy.Network;
using Fantasy.Tasks;
using MemoryPack;

namespace Fantasy.Roaming;

/// <summary>
/// Terminus 离开当前 Scene 的原因。
/// </summary>
public enum TerminusDisposeReason
{
    /// <summary>
    /// 源端关闭了到这个 Scene 的路由。
    /// </summary>
    RouteClosed = 1,
    /// <summary>
    /// 目标端自己关闭：业务层调用了 Close / Dispose，或者 Scene 正在关闭。
    /// </summary>
    Closed = 2,
    /// <summary>
    /// 已经传送到另一个 Scene。
    /// </summary>
    Transfer = 3,
    /// <summary>
    /// 传送到本 Scene 的过程失败了，刚建好的 Terminus 被撤销；原 Scene 上的 Terminus 仍然有效。
    /// </summary>
    TransferFailed = 4
}

/// <summary>
/// 管理当前 Scene 上的全部 <see cref="Terminus"/>，按 roamingId 索引。
/// </summary>
public sealed class TerminusScheduler(Scene scene) : IAssemblyLifecycle
{
    private sealed class NoLifecycle : TerminusLifecycle
    {
        public override int RoamingType => 0;
    }
    
    private bool _isClosed;

    private static readonly TerminusLifecycle Default = new NoLifecycle();
    
    private readonly Dictionary<int, TerminusLifecycle> _lifecycles = new();
    private readonly Dictionary<long, Terminus> _terminals = new();
    private readonly Dictionary<IEntity, Terminus> _entities = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<long, List<int>> _manifestRoamingTypes = new();

    /// <summary>
    /// 指定 roamingType 的生命周期回调；业务层没有提供时返回一个什么都不做的。
    /// </summary>
    internal TerminusLifecycle Lifecycle(int roamingType)
    {
        return _lifecycles.GetValueOrDefault(roamingType, Default);
    }

    internal async FTask<TerminusScheduler> Initialize()
    {
        await AssemblyLifecycle.Add(this);
        return this;
    }

    public Task OnLoad(AssemblyManifest assemblyManifest)
    {
        return AssemblyLifecycle.RunOnContext(scene.Context, () =>
        {
            // 重载时先摘掉这个程序集上一次注册的。
            Unload(assemblyManifest.AssemblyManifestId);
            var roamingTypes = new List<int>();
            _manifestRoamingTypes[assemblyManifest.AssemblyManifestId] = roamingTypes;

            foreach (var lifecycle in assemblyManifest.CreateCollected<TerminusLifecycle>(scene.SceneType))
            {
                Register(lifecycle);
                roamingTypes.Add(lifecycle.RoamingType);
            }
        });
    }

    public Task OnUnload(AssemblyManifest assemblyManifest)
    {
        return AssemblyLifecycle.RunOnContext(scene.Context, () => Unload(assemblyManifest.AssemblyManifestId));
    }

    internal void Register(TerminusLifecycle lifecycle)
    {
        if (!_lifecycles.TryAdd(lifecycle.RoamingType, lifecycle))
        {
            throw new InvalidOperationException(
                $"RoamingType {lifecycle.RoamingType} already has a TerminusLifecycle '{_lifecycles[lifecycle.RoamingType].GetType()}' on scene '{scene.SceneType}'; '{lifecycle.GetType()}' cannot be registered.");
        }
    }

    private void Unload(long assemblyManifestId)
    {
        if (_manifestRoamingTypes.Remove(assemblyManifestId, out var roamingTypes))
        {
            foreach (var roamingType in roamingTypes)
            {
                _lifecycles.Remove(roamingType);
            }
        }
    }

    /// <summary>
    /// 尝试获取指定 roamingId 的 Terminus。
    /// </summary>
    public bool TryGet(long roamingId, out Terminus terminus)
    {
        return _terminals.TryGetValue(roamingId, out terminus);
    }

    /// <summary>
    /// 尝试获取一个实体关联的 Terminus。
    /// </summary>
    public bool TryGet(IEntity entity, out Terminus terminus)
    {
        return _entities.TryGetValue(entity, out terminus);
    }

    internal async FTask<(uint ErrorCode, Terminus Terminus)> OpenRoute(long roamingId, int roamingType, UInt128 ownerPeerId, byte[] args)
    {
        if (_isClosed)
        {
            return (FrameworkErrorCode.ErrRoamingClosed, null);
        }

        if (_terminals.TryGetValue(roamingId, out var terminus))
        {
            // 还在创建（OnCreate 没跑完）或还在接收传送：既不能当成建好的返回，也不能接管，让调用方稍后重试。
            if (!terminus.IsReported)
            {
                return (FrameworkErrorCode.ErrRoamingNotReady, null);
            }

            if (terminus.OwnerPeerId == ownerPeerId)
            {
                // 同一个归属重复 OpenRoute 是幂等的。
                return (FrameworkErrorCode.Success, terminus);
            }

            // 另一个上下文来接管：通知原归属这条路由已经不属于它，然后换归属。
            var evicted = EvictedMessage.Create();
            evicted.RoamingType = terminus.RoamingType;
            evicted.ControlPeerId = terminus.PeerId;
            // ReSharper disable once MethodHasAsyncOverload
            RoamingContext.Notify(scene, terminus.OwnerPeerId, evicted);
            terminus.TakeOver(ownerPeerId);
            await Lifecycle(roamingType).OnTakeover(terminus, args);
        }
        else
        {
            terminus = new Terminus(scene, roamingId, roamingType, ownerPeerId);
            _terminals.Add(roamingId, terminus);

            try
            {
                await Lifecycle(roamingType).OnCreate(terminus, args);
            }
            catch (Exception e)
            {
                // 创建失败不能留下空壳：否则下一次 OpenRoute 会把它当成建好的直接返回成功。
                Log.Error(e);
                Discard(terminus);
                return (FrameworkErrorCode.ErrRoamingClosed, null);
            }
        }

        // 业务层可能在事件里就把它销毁了。
        if (terminus.IsDisposed || terminus.IsDestroying)
        {
            return (FrameworkErrorCode.ErrRoamingClosed, null);
        }

        terminus.IsReported = true;
        return (FrameworkErrorCode.Success, terminus);
    }

    /// <summary>
    /// 接收一个从别的 Scene 传送过来的 Terminus，并把新地址提交给源端。
    /// </summary>
    internal async FTask<uint> Accept(long roamingId, int roamingType, UInt128 ownerPeerId, uint routeVersion, byte[] payload, byte[] entityData = null, bool autoDisposeEntity = false)
    {
        if (_isClosed)
        {
            return FrameworkErrorCode.ErrRoamingClosed;
        }

        // 同一个 roamingId 在一个 Scene 上只能有一个 Terminus。
        if (_terminals.ContainsKey(roamingId))
        {
            return FrameworkErrorCode.ErrRoamingMigrateFailed;
        }

        // 原 Scene 把绑定的实体带过来了：先还原并接入当前 Scene（执行它的 DeserializeSystem），失败时什么都不留下。
        Fantasy.Entitas.Entity carried = null;

        if (entityData != null)
        {
            try
            {
                carried = MemoryPackSerializer.Deserialize<Fantasy.Entitas.Entity>(entityData);
                carried.Deserialize(scene);
            }
            catch (Exception e)
            {
                Log.Error(e);
                DisposeCarried(carried, carried?.PeerId ?? 0);
                return FrameworkErrorCode.ErrRoamingMigrateFailed;
            }
        }

        // 实体销毁后会回对象池被别人复用：之后只在它的 PeerId 没变时才认为还是带过来的那一个。
        var carriedPeerId = carried?.PeerId ?? 0;

        if (carried != null && (carriedPeerId == 0 || _isClosed || _terminals.ContainsKey(roamingId)))
        {
            // 实体的 DeserializeSystem 里把它自己销毁了，或者关掉了调度器、抢先建了同一个 roamingId 的 Terminus。
            DisposeCarried(carried, carriedPeerId);
            return FrameworkErrorCode.ErrRoamingMigrateFailed;
        }

        var terminus = new Terminus(scene, roamingId, roamingType, ownerPeerId)
        {
            RouteVersion = routeVersion,
            TransferPayload = payload
        };

        _terminals.Add(roamingId, terminus);

        try
        {
            if (carried != null)
            {
                // 源端还不知道新地址，这里的绑定不需要和它交互，立即完成。
                await terminus.BindEntity(carried, autoDisposeEntity);
            }

            await Lifecycle(roamingType).OnTransferIn(terminus, payload);

            // 业务层在 OnTransferIn 里重建并绑定了实体：执行它的 TransferIn 系统。
            if (terminus.Entity is Fantasy.Entitas.Entity entity)
            {
                await scene.EntitySystemScheduler.TransferIn(entity);
            }
        }
        catch (Exception e)
        {
            // 接收失败不能留下空壳：否则这个 roamingId 以后再也传送不进来。源端收到错误码后按原样继续服务。
            Log.Error(e);
            Discard(terminus);
            DisposeCarried(carried, carriedPeerId);
            return FrameworkErrorCode.ErrRoamingMigrateFailed;
        }

        if (terminus.IsDisposed || terminus.IsDestroying)
        {
            DisposeCarried(carried, carriedPeerId);
            return FrameworkErrorCode.ErrRoamingClosed;
        }

        var error = await terminus.CommitMigrate(routeVersion);

        if (error != FrameworkErrorCode.Success)
        {
            // 源端没有接受新地址：撤销刚建好的 Terminus，原 Scene 会按原样继续服务。
            await DestroyAsync(terminus, TerminusDisposeReason.TransferFailed);
            DisposeCarried(carried, carriedPeerId);
            return error;
        }

        terminus.IsReported = true;
        return FrameworkErrorCode.Success;
    }

    /// <summary>
    /// 撤掉一个没有建成的 Terminus（OnCreate 或 OnTransferIn 抛了异常）。它没有成功创建过，所以不发 OnDispose。
    /// </summary>
    private void Discard(Terminus terminus)
    {
        if (terminus.IsDisposed || terminus.IsDestroying)
        {
            return;
        }

        terminus.IsDestroying = true;

        if (_terminals.TryGetValue(terminus.RoamingId, out var current) && ReferenceEquals(current, terminus))
        {
            _terminals.Remove(terminus.RoamingId);
        }

        terminus.Destroy();
    }

    internal async FTask CloseRoute(long roamingId, UInt128 ownerPeerId)
    {
        // 不存在，或已经属于别的归属：对发起方来说目标已经达成。
        if (_terminals.TryGetValue(roamingId, out var terminus) && terminus.OwnerPeerId == ownerPeerId)
        {
            await DestroyAsync(terminus, TerminusDisposeReason.RouteClosed);
        }
    }

    /// <summary>
    /// 销毁一个 Terminus：从索引摘除，发布事件，事件处理完成后清理；自己关闭的还要通知源端。
    /// </summary>
    internal async FTask DestroyAsync(Terminus terminus, TerminusDisposeReason reason)
    {
        if (terminus.IsDisposed || terminus.IsDestroying)
        {
            return;
        }

        terminus.IsDestroying = true;

        // 先从索引摘除，事件处理期间到来的 OpenRoute 会创建新的 Terminus。
        if (_terminals.TryGetValue(terminus.RoamingId, out var current) && ReferenceEquals(current, terminus))
        {
            _terminals.Remove(terminus.RoamingId);
        }

        // 销毁会清空这些字段，通知源端时还要用。
        var ownerPeerId = terminus.OwnerPeerId;
        var roamingType = terminus.RoamingType;
        var terminusPeerId = terminus.PeerId;

        try
        {
            await Lifecycle(terminus.RoamingType).OnDispose(terminus, reason);
        }
        catch (Exception e)
        {
            // 业务层收尾出错只记日志：Terminus 照常销毁、照常通知源端，也不能打断其他 Terminus 的关闭（关服时）。
            Log.Error(e);
        }
        finally
        {
            terminus.Destroy();
        }

        // 源端发起的关闭不需要再告诉它。
        if (reason != TerminusDisposeReason.Closed)
        {
            return;
        }

        var closed = TerminusClosedMessage.Create();
        closed.RoamingType = roamingType;
        closed.ControlPeerId = terminusPeerId;
        await RoamingContext.NotifyAsync(scene, ownerPeerId, closed);
    }

    // 传送没有成功：带过来的实体是框架建的，原 Scene 还留着原件，这里的这一份要销毁（不管 AutoDisposeEntity）。
    private static void DisposeCarried(Fantasy.Entitas.Entity carried, UInt128 carriedPeerId)
    {
        if (carried != null && carriedPeerId != 0 && carried.PeerId == carriedPeerId)
        {
            carried.Dispose();
        }
    }

    /// <summary>
    /// 检查一个实体能不能关联到 Terminus：必须在当前 Scene 里，并且还没有关联别的 Terminus。不满足时抛出异常。
    /// </summary>
    internal void CheckBindable(IEntity entity)
    {
        if (entity.PeerId == 0 || !scene.TryGetEntity(entity.PeerId, out var found) || !ReferenceEquals(found, entity))
        {
            throw new InvalidOperationException("The entity must be added to the scene before it is bound to a Terminus.");
        }

        if (_entities.ContainsKey(entity))
        {
            throw new InvalidOperationException("The entity is already bound to a Terminus.");
        }
    }

    internal void IndexEntity(IEntity entity, Terminus terminus)
    {
        CheckBindable(entity);
        _entities.Add(entity, terminus);
    }

    internal void UnindexEntity(IEntity entity)
    {
        _entities.Remove(entity);
    }

    /// <summary>
    /// 一个实体从 Scene 中移除了：如果它关联着 Terminus，Terminus 随之关闭。
    /// </summary>
    internal void OnEntityRemoved(IEntity entity)
    {
        if (_entities.Count == 0 || !_entities.Remove(entity, out var terminus))
        {
            return;
        }

        // 实体正在被移除（通常就是在它自己的 Dispose 里）：不能再反过来销毁它，也不能再留着它的引用。
        terminus.ForgetEntity();
        terminus.Dispose();
    }

    /// <summary>
    /// 关闭全部 Terminus 并等待各自的源端确认；之后不再接受新的 OpenRoute。
    /// </summary>
    internal async FTask CloseAsync()
    {
        _isClosed = true;
        AssemblyLifecycle.Remove(this);

        // 先让每个 Terminus 都走完本地销毁并把通知发出去，再逐个等待确认。
        var closing = _terminals.Values.ToArray().Select(terminus => DestroyAsync(terminus, TerminusDisposeReason.Closed)).ToArray();

        foreach (var close in closing)
        {
            await close;
        }
    }

    /// <summary>
    /// 关闭全部 Terminus，不等待；之后不再接受新的 OpenRoute。
    /// </summary>
    internal void Close()
    {
        CloseAsync().Coroutine();
    }
}