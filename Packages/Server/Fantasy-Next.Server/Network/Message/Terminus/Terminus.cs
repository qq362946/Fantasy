using Fantasy.Collections;
using Fantasy.IdFactory;
using Fantasy.Network;
using Fantasy.Tasks;
using MemoryPack;

namespace Fantasy.Roaming;

/// <summary>
/// 目标 Scene 上的漫游终端：一个 roamingId 在这个 Scene 里的落脚点。
/// </summary>
public sealed class Terminus : IEntity
{
    // 其他 roamingType 的目标地址缓存；PeerId 为 0 表示"已知当前不可用"。Epoch 用来丢弃乱序到达的旧地址。
    private Dictionary<int, (UInt128 PeerId, uint Epoch)> _peers;
    // 正在向源端查询地址的 roamingType，以及等待查询结果的调用方（按到达顺序）。
    private Dictionary<int, List<FTask<UInt128>>> _resolving;
    // 传送时等待源端的消息；等待期间不为 null。
    private FTask<bool> _barrier;
    private long _barrierTimerId;

    /// <summary>
    /// 所在的 Scene。
    /// </summary>
    public Scene Scene { get; private set; }

    /// <summary>
    /// 业务层定义的稳定身份。
    /// </summary>
    public long RoamingId { get; private set; }

    /// <summary>
    /// 当前 Scene 对应的漫游类型。
    /// </summary>
    public int RoamingType { get; private set; }

    /// <summary>
    /// 自身地址；销毁后为 0。
    /// </summary>
    public UInt128 PeerId { get; private set; }

    /// <summary>
    /// 归属的 RoamingContext 地址。
    /// </summary>
    public UInt128 OwnerPeerId { get; private set; }

    /// <summary>
    /// 路由地址的版本号，与源端对齐。
    /// </summary>
    public uint RouteVersion { get; internal set; }

    /// <summary>
    /// 传送时随 Terminus 带到新 Scene 的业务数据。
    /// 在 <see cref="TerminusLifecycle.OnTransferOut"/> 事件里写入，在新 Scene 作为 <see cref="TerminusLifecycle.OnTransferIn"/> 的参数交给业务层。
    /// </summary>
    public byte[] TransferPayload { get; set; }

    /// <summary>
    /// 是否正在更换地址：传送途中，或者正在更换关联的实体。
    /// </summary>
    public bool IsMigrating { get; private set; }

    /// <summary>
    /// 关联的业务实体；关联后，发往这个 Terminus 的漫游消息由它处理。
    /// </summary>
    public IEntity Entity { get; private set; }

    /// <summary>
    /// Terminus 销毁时是否同时销毁关联的实体。反过来，关联的实体从 Scene 移除时 Terminus 一定会关闭。
    /// </summary>
    public bool AutoDisposeEntity { get; internal set; }

    /// <summary>
    /// 业务消息的目标地址：关联的实体，没有时是自身。
    /// </summary>
    internal UInt128 TargetPeerId => Entity?.PeerId ?? PeerId;

    /// <summary>
    /// 源端是否已经知道这个 Terminus 的地址。在此之前（还在 TerminusLifecycle.OnCreate / OnTransferIn 里）不能传送。
    /// </summary>
    internal bool IsReported;
    
    /// <summary>
    /// 销毁流程已经开始（正在发布事件），防止重复进入。
    /// </summary>
    internal bool IsDestroying;

    /// <inheritdoc />
    public bool IsDisposed => PeerId == 0;

    internal Terminus(Scene scene, long roamingId, int roamingType, UInt128 ownerPeerId)
    {
        Scene = scene;
        RoamingId = roamingId;
        RoamingType = roamingType;
        OwnerPeerId = ownerPeerId;
        RouteVersion = 1;
        PeerId = scene.PeerIdFactory.Create();
        scene.AddEntity(this);
    }

    #region Message

    /// <summary>
    /// 给客户端发一条消息。
    /// </summary>
    public void SendToClient<T>(T message) where T : IMessage
    {
        if (IsDisposed)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }

        Scene.PeerMessenger.Post(OwnerPeerId, message, typeof(T));
    }

    /// <summary>
    /// 给多个 Terminus 的客户端发同一条消息：只序列化一次，发往同一个 Gate 的合成一个内网包。
    /// 这些 Terminus 要在同一个 Scene 上，在它的线程调用。已销毁的被跳过，重复的会收到多次，客户端不在线时丢弃。
    /// 消息按 AutoReturn 归还一次，调用之后不要再读写它。
    /// </summary>
    public static void BroadcastToClient<T>(IEnumerable<Terminus> termini, T message) where T : IMessage
    {
        using var lease = OneToManyListPool<uint, UInt128>.Rent(out var gates);
        Scene scene = null;

        foreach (var terminus in termini)
        {
            if (terminus is not { IsDisposed: false })
            {
                continue;
            }

            scene ??= terminus.Scene;
            gates.Add(PeerIdStruct.GetSceneId(terminus.OwnerPeerId), terminus.OwnerPeerId);
        }

        if (scene == null)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }

        RoamingBroadcast.Send(scene, gates, message);
    }

    /// <summary>
    /// 向同一个 roamingId 在另一个 roamingType 上的 Terminus 直接发送一条单向消息，不回执。对方不可用时消息被丢弃。
    /// </summary>
    public void Send<T>(T message) where T : IPeerRoamingMessage
    {
        SendAsync(message).Coroutine();
    }

    private async FTask SendAsync<T>(T message) where T : IPeerRoamingMessage
    {
        var scene = Scene;
        var peerId = await ResolveAsync(message.RoamingType);

        if (peerId == 0 || IsDisposed)
        {
            if (message.AutoReturn)
            {
                message.Dispose();
            }

            return;
        }

        scene.PeerMessenger.Post(peerId, message);
    }

    /// <summary>
    /// 向同一个 roamingId 在另一个 roamingType 上的 Terminus 直接发起调用。
    /// </summary>
    /// <returns>对方的响应；对方不可用时返回带错误码的响应。</returns>
    public async FTask<IPeerResponse> Call<T>(T request) where T : IPeerRoamingRequest
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        var scene = Scene;
        var opCode = request.OpCode();
        var roamingType = request.RoamingType;
        var peerId = await ResolveAsync(roamingType);

        if (peerId == 0 || IsDisposed)
        {
            if (request.AutoReturn)
            {
                request.Dispose();
            }

            return scene.MessageDispatcher.CreateFailRoamingResponse(opCode, FrameworkErrorCode.ErrRoamingNoRoute);
        }

        var response = await scene.PeerMessenger.Call(peerId, request);

        if (response.ErrorCode == FrameworkErrorCode.ErrNotFoundPeer)
        {
            // 缓存的地址已经失效（失效通知还在路上）：丢掉它，下次重新查询。
            _peers?.Remove(roamingType);
        }

        return response;
    }

    private FTask<UInt128> ResolveAsync(int roamingType)
    {
        if (IsDisposed)
        {
            return FTask<UInt128>.FromResult(0);
        }

        if (_peers != null && _peers.TryGetValue(roamingType, out var cached) && cached.PeerId != 0)
        {
            return FTask<UInt128>.FromResult(cached.PeerId);
        }

        // 所有调用方（包括第一个）都排进同一个等待列表，查询结果回来后按到达顺序唤醒，保证消息不乱序。
        var waiter = FTask<UInt128>.Create();
        _resolving ??= new Dictionary<int, List<FTask<UInt128>>>();

        if (_resolving.TryGetValue(roamingType, out var waiters))
        {
            waiters.Add(waiter);
            return waiter;
        }

        waiters = [waiter];
        _resolving.Add(roamingType, waiters);
        QueryAsync(roamingType, waiters).Coroutine();
        return waiter;
    }

    private async FTask QueryAsync(int roamingType, List<FTask<UInt128>> waiters)
    {
        UInt128 peerId = 0;

        try
        {
            var request = ResolveRouteRequest.Create();
            request.RoamingType = roamingType;
            var ownerPeerId = OwnerPeerId;
            using var response = await Scene.PeerMessenger.Call(ownerPeerId, request);
            
            if (response is ResolveRouteResponse { ErrorCode: FrameworkErrorCode.Success } resolved && !IsDisposed && ownerPeerId == OwnerPeerId)
            {
                peerId = Remember(roamingType, resolved.TerminusPeerId, resolved.Epoch);
            }
        }
        catch (Exception e)
        {
            Log.Error(e);
        }

        if (IsDisposed)
        {
            // 销毁时已经让全部等待者以"不可用"结束了。
            return;
        }

        _resolving.Remove(roamingType);

        foreach (var waiter in waiters)
        {
            waiter.SetResult(peerId);
        }
    }

    /// <summary>
    /// 记下一个 roamingType 的地址，返回当前应当使用的地址。比已知信息更旧的地址会被忽略。
    /// </summary>
    private UInt128 Remember(int roamingType, UInt128 peerId, uint epoch)
    {
        _peers ??= new Dictionary<int, (UInt128 PeerId, uint Epoch)>();

        if (_peers.TryGetValue(roamingType, out var known) && known.Epoch > epoch)
        {
            return known.PeerId;
        }

        _peers[roamingType] = (peerId, epoch);
        return peerId;
    }

    /// <summary>
    /// 源端通知：另一个 roamingType 的地址变了。
    /// </summary>
    internal void OnRouteChanged(UInt128 ownerPeerId, int roamingType, UInt128 peerId, uint epoch)
    {
        // 被接管之后，原归属迟到的通知不能再用：它的 Epoch 和新归属的不是同一个计数，比不了大小。
        if (ownerPeerId != OwnerPeerId)
        {
            return;
        }

        Remember(roamingType, peerId, epoch);
    }

    #endregion

    #region Entity

    /// <summary>
    /// 绑定一个业务实体：之后发往这个 Terminus 的漫游消息由它处理，处理器的 TEntity 就是它的类型。
    /// </summary>
    /// <remarks>
    /// 在 <see cref="TerminusLifecycle.OnCreate"/> 或 <see cref="TerminusLifecycle.OnTransferIn"/> 里调用时不需要和源端协商，立即完成。
    /// 之后再调用，会先让源端暂停这条路由，换好地址后再放行，期间的消息不会丢也不会乱序。
    /// 绑定的实体从 Scene 中移除时，Terminus 一定会随之关闭。
    /// </remarks>
    /// <param name="entity">要关联的实体，必须已经加入当前 Scene。</param>
    /// <param name="autoDispose">Terminus 销毁时是否同时销毁这个实体。</param>
    /// <returns>0 表示成功；其他值为 <see cref="FrameworkErrorCode"/> 中的错误码。</returns>
    public async FTask<uint> BindEntity(IEntity entity, bool autoDispose)
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (IsDisposed)
        {
            return FrameworkErrorCode.ErrRoamingClosed;
        }
        
        if (Entity != null)
        {
            throw new InvalidOperationException($"Terminus {RoamingId} is already bound to an entity.");
        }

        // 先检查实体，再去让源端暂停路由：不合法的实体不应该让路由白白停一次。
        Scene.TerminusScheduler.CheckBindable(entity);

        if (!IsReported)
        {
            // 源端还不知道这个 Terminus 的地址，直接关联即可：稍后报给它的就是实体的地址。
            SetEntity(entity, autoDispose);
            return FrameworkErrorCode.Success;
        }

        if (IsMigrating)
        {
            return FrameworkErrorCode.ErrRoamingNotReady;
        }

        var error = await BeginMigrate();

        if (error != FrameworkErrorCode.Success)
        {
            return error;
        }

        try
        {
            SetEntity(entity, autoDispose);
        }
        catch
        {
            // 等待源端期间实体被移除或被别的 Terminus 关联了：让源端恢复路由。
            AbortMigrate();
            throw;
        }

        error = await CommitMigrate(RouteVersion);

        if (IsDisposed)
        {
            return FrameworkErrorCode.ErrRoamingClosed;
        }

        if (error != FrameworkErrorCode.Success)
        {
            // 源端没有接受新地址：恢复成没有关联实体的状态，路由按原地址放行。
            ClearEntity();
            AbortMigrate();
            return error;
        }

        IsMigrating = false;
        return FrameworkErrorCode.Success;
    }

    private void SetEntity(IEntity entity, bool autoDispose)
    {
        Scene.TerminusScheduler.IndexEntity(entity, this);
        Entity = entity;
        AutoDisposeEntity = autoDispose;
    }

    /// <summary>
    /// 关联的实体已经从 Scene 移除（索引也已摘掉）：立刻放开对它的引用。
    /// 实体随后会回到对象池，Terminus 关闭流程里的异步回调不能再拿到它。
    /// </summary>
    internal void ForgetEntity()
    {
        Entity = null;
        AutoDisposeEntity = false;
    }

    private void ClearEntity()
    {
        if (Entity == null)
        {
            return;
        }

        Scene.TerminusScheduler.UnindexEntity(Entity);
        Entity = null;
        AutoDisposeEntity = false;
    }

    #endregion

    #region Transfer

    /// <summary>
    /// 把这个 Terminus 传送到另一个 Scene。成功后当前 Scene 上的 Terminus 被销毁。
    /// </summary>
    /// <remarks>
    /// 传送期间源端暂停这条路由：客户端的消息排队等待，传送完成后按序发往新 Scene；失败时按序发回当前 Scene，Terminus 原样保留。
    /// 失败时先调用 <see cref="TerminusLifecycle.OnTransferFailed"/>，业务层在那里撤销离开前做的收尾，之后排队的消息才放行。
    /// 绑定的实体标了 [EntitySerialize(Transfer = true)] 时，框架把它连同同样标了的组件一起带到新 Scene，
    /// 在那里还原并重新绑定（<see cref="AutoDisposeEntity"/> 保持不变），传送成功后当前 Scene 上的这一份一定会销毁。
    /// 其他实体框架不搬运：需要带走的数据在 <see cref="TerminusLifecycle.OnTransferOut"/> 里写入 <see cref="TransferPayload"/>，
    /// 新 Scene 在 <see cref="TerminusLifecycle.OnTransferIn"/> 里用它重建实体并重新调用 <see cref="BindEntity"/>；
    /// 这种情况下传送成功后，当前 Scene 上的实体按 <see cref="AutoDisposeEntity"/> 决定是否销毁。
    /// 调用方要保证传送时这个 Terminus 上没有其他正在执行的异步逻辑。
    /// </remarks>
    /// <param name="targetScenePeerId">目标 Scene 的地址。</param>
    /// <returns>0 表示成功；其他值为 <see cref="FrameworkErrorCode"/> 中的错误码。</returns>
    public async FTask<uint> Transfer(UInt128 targetScenePeerId)
    {
        if (IsDisposed)
        {
            return FrameworkErrorCode.ErrRoamingClosed;
        }

        var scene = Scene;

        if (targetScenePeerId == scene.PeerId)
        {
            return FrameworkErrorCode.Success;
        }

        if (IsMigrating || !IsReported)
        {
            return FrameworkErrorCode.ErrRoamingNotReady;
        }

        var error = await BeginMigrate();

        if (error != FrameworkErrorCode.Success)
        {
            return error;
        }

        byte[] carried = null;

        try
        {
            // 先让实体自己的 TransferOut 系统收尾，再让业务层在 OnTransferOut 里打包数据。
            if (Entity is Fantasy.Entitas.Entity entity)
            {
                await scene.EntitySystemScheduler.TransferOut(entity);
            }

            await scene.TerminusScheduler.Lifecycle(RoamingType).OnTransferOut(this, targetScenePeerId);

            if (IsDisposed)
            {
                return FrameworkErrorCode.ErrRoamingClosed;
            }

            // 绑定的实体参与传送时由框架带走：连同组件一起打包，新 Scene 还原后重新绑定。
            if (Entity is Fantasy.Entitas.Entity { IsDisposed: false } bound && bound.IsTransferable)
            {
                carried = Fantasy.Entitas.Entity.SerializeForTransfer(bound);
            }

            var request = TransferRequest.Create();
            request.RoamingId = RoamingId;
            request.RoamingType = RoamingType;
            request.OwnerPeerId = OwnerPeerId;
            request.RouteVersion = RouteVersion;
            request.Payload = TransferPayload;
            request.Entity = carried;
            request.AutoDisposeEntity = AutoDisposeEntity;
            using var response = await scene.PeerMessenger.Call(targetScenePeerId, request);
            error = response.ErrorCode;
        }
        catch (Exception e)
        {
            Log.Error(e);
            error = FrameworkErrorCode.ErrRoamingMigrateFailed;
        }

        if (IsDisposed)
        {
            // 等待期间这里的 Terminus 已经被关掉了（例如源端关闭了路由）。
            return error == FrameworkErrorCode.Success ? FrameworkErrorCode.Success : FrameworkErrorCode.ErrRoamingClosed;
        }

        if (error != FrameworkErrorCode.Success)
        {
            // 新 Scene 没有接住，这里的 Terminus 原样保留。
            // 实体的 TransferOut 系统和 OnTransferOut 可能已经执行过：先让业务层恢复状态，再通知源端按原地址放行排队的消息。
            try
            {
                await scene.TerminusScheduler.Lifecycle(RoamingType).OnTransferFailed(this, error);
            }
            catch (Exception e)
            {
                Log.Error(e);
            }

            if (IsDisposed)
            {
                return FrameworkErrorCode.ErrRoamingClosed;
            }

            AbortMigrate();
            return error;
        }

        if (carried != null)
        {
            // 实体已经搬到新 Scene：这里的这一份不管绑定时怎么设置都要销毁，否则会同时存在两份。
            AutoDisposeEntity = true;
        }

        await scene.TerminusScheduler.DestroyAsync(this, TerminusDisposeReason.Transfer);
        return FrameworkErrorCode.Success;
    }

    /// <summary>
    /// 请求源端暂停这条路由，并等到消息到达：此时在它之前转发的消息都已经处理完。
    /// </summary>
    private async FTask<uint> BeginMigrate()
    {
        var scene = Scene;
        var barrier = _barrier = FTask<bool>.Create();
        IsMigrating = true;
        _barrierTimerId = scene.TimerScheduler.OnceTimer(Config.Roaming.MigrateTimeout, () => CompleteBarrier(false));

        uint error;
        // 请求没有得到明确答复时，源端可能已经暂停了路由，失败后要发一次取消。
        var mayHaveBegun = true;

        try
        {
            var request = MigrateBeginRequest.Create();
            request.RoamingType = RoamingType;
            request.RouteVersion = RouteVersion;
            using var response = await scene.PeerMessenger.Call(OwnerPeerId, request);
            error = response.ErrorCode;
            mayHaveBegun = error == FrameworkErrorCode.Success;
        }
        catch (Exception e)
        {
            Log.Error(e);
            error = FrameworkErrorCode.ErrRoamingMigrateFailed;
        }

        // 走的是另一条连接，可能比上面的响应先到；那样的话这里会立即得到结果。
        if (error == FrameworkErrorCode.Success && !await barrier)
        {
            error = FrameworkErrorCode.ErrRoamingMigrateFailed;
        }

        if (IsDisposed)
        {
            return FrameworkErrorCode.ErrRoamingClosed;
        }

        if (error == FrameworkErrorCode.Success)
        {
            return FrameworkErrorCode.Success;
        }

        CompleteBarrier(false);

        if (mayHaveBegun)
        {
            AbortMigrate();
        }
        else
        {
            IsMigrating = false;
        }

        return error;
    }

    /// <summary>
    /// 把当前的目标地址提交给源端，由它切换路由并放行排队的消息。
    /// </summary>
    internal async FTask<uint> CommitMigrate(uint fromVersion)
    {
        var scene = Scene;

        try
        {
            var request = MigrateCommitRequest.Create();
            request.RoamingType = RoamingType;
            request.RouteVersion = fromVersion;
            request.TerminusPeerId = TargetPeerId;
            request.ControlPeerId = PeerId;
            request.ScenePeerId = scene.PeerId;
            using var response = await scene.PeerMessenger.Call(OwnerPeerId, request);

            if (response.ErrorCode != FrameworkErrorCode.Success)
            {
                return response.ErrorCode;
            }

            if (response is MigrateCommitResponse committed && !IsDisposed)
            {
                RouteVersion = committed.RouteVersion;
            }

            return FrameworkErrorCode.Success;
        }
        catch (Exception e)
        {
            Log.Error(e);
            return FrameworkErrorCode.ErrRoamingMigrateFailed;
        }
    }

    private void AbortMigrate()
    {
        IsMigrating = false;
        var message = MigrateAbortMessage.Create();
        message.RoamingType = RoamingType;
        message.RouteVersion = RouteVersion;
        RoamingContext.Notify(Scene, OwnerPeerId, message);
    }

    /// <summary>
    /// 源端的消息到了。
    /// </summary>
    internal void OnBarrier(uint version)
    {
        if (IsMigrating && version == RouteVersion)
        {
            CompleteBarrier(true);
        }
    }

    private void CompleteBarrier(bool arrived)
    {
        var barrier = _barrier;

        if (barrier == null)
        {
            return;
        }

        _barrier = null;

        if (_barrierTimerId != 0)
        {
            Scene.TimerScheduler.Remove(ref _barrierTimerId);
        }

        barrier.SetResult(arrived);
    }

    #endregion
    
    /// <summary>
    /// 被另一个上下文接管（玩家从别的 Gate 登录）：换归属，原归属给的其他路由地址全部作废。
    /// </summary>
    internal void TakeOver(UInt128 ownerPeerId)
    {
        OwnerPeerId = ownerPeerId;
        _peers?.Clear();
    }

    /// <summary>
    /// 关闭这个 Terminus 并通知源端；源端对应的路由会变为损坏状态。
    /// </summary>
    /// <remarks>
    /// 先发布 <see cref="TerminusLifecycle.OnDispose"/>（原因为 Closed），事件处理完成后销毁，再等待源端确认收到通知。可重复调用。
    /// </remarks>
    public async FTask CloseAsync()
    {
        if (IsDisposed)
        {
            return;
        }

        await Scene.TerminusScheduler.DestroyAsync(this, TerminusDisposeReason.Closed);
    }

    /// <summary>
    /// 关闭这个 Terminus 并通知源端，不等待。可重复调用。
    /// </summary>
    public void Dispose()
    {
        CloseAsync().Coroutine();
    }

    /// <summary>
    /// 清理本地状态并从 Scene 中移除。只由 <see cref="TerminusScheduler"/> 在销毁流程的最后调用。
    /// </summary>
    internal void Destroy()
    {
        if (IsDisposed)
        {
            return;
        }

        // 还在等的传送：让它以失败结束。
        CompleteBarrier(false);
        IsMigrating = false;
        TransferPayload = null;

        var entity = Entity;
        var disposeEntity = AutoDisposeEntity;
        // 先解除实体索引，再销毁实体：否则实体移除时又会回头来关闭这个 Terminus。
        ClearEntity();

        Scene.RemoveEntity(this, false);
        PeerId = 0;
        OwnerPeerId = 0;
        Scene = null;
        _peers = null;

        if (_resolving != null)
        {
            // 还在等地址的调用方：让它们以"不可用"结束。
            var pending = _resolving.Values.SelectMany(waiters => waiters).ToArray();
            _resolving = null;

            foreach (var waiter in pending)
            {
                waiter.SetResult(0);
            }
        }

        if (disposeEntity && entity is { IsDisposed: false })
        {
            entity.Dispose();
        }
    }
}
