using Fantasy.Collections;
using Fantasy.IdFactory;
using Fantasy.Network;
using Fantasy.Stream;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

/// <summary>
/// 一个 roamingId 在源端（通常是 Gate）的漫游上下文。
/// </summary>
/// <remarks>
/// 它不属于 Session：Session 可以更换，而它的 <see cref="PeerId"/> 在整个生命周期内不变，
/// 目标端的 Terminus 只认这个地址。
/// </remarks>
public sealed class RoamingContext : IEntity
{
    private readonly Dictionary<int, RoamingRoute> _routes = new();
    // 路由表每变化一次加 1，随地址一起发给 Terminus，让它们能丢弃乱序到达的旧地址。
    private uint _epoch;
    private long _keepAliveTimerId;

    /// <summary>
    /// 所在的 Scene。
    /// </summary>
    public Scene Scene { get; private set; }

    /// <summary>
    /// 业务层定义的稳定身份。
    /// </summary>
    public long RoamingId { get; private set; }

    /// <summary>
    /// 稳定的回程地址，创建后不再变化；关闭后为 0。
    /// </summary>
    public UInt128 PeerId { get; private set; }

    /// <summary>
    /// 当前绑定的 Session；客户端离线、上下文处于保活期时为 null。
    /// </summary>
    public Session Session { get; private set; }

    /// <summary>
    /// 是否有 Session 绑定着；为 false 表示客户端离线、上下文处于保活期。
    /// </summary>
    public bool IsOnline => Session != null;

    /// <summary>
    /// Session 断开后保留上下文的毫秒数；小于等于 0 表示立即关闭。
    /// </summary>
    public int KeepAliveMs { get; internal set; }

    /// <inheritdoc />
    public bool IsDisposed => PeerId == 0;

    internal RoamingContext(Scene scene, long roamingId, Session session)
    {
        Scene = scene;
        RoamingId = roamingId;
        PeerId = scene.PeerIdFactory.Create();
        scene.AddEntity(this);
        Attach(session);
    }

    #region Route

    /// <summary>
    /// 指定 roamingType 的路由是否已经打开完成。
    /// </summary>
    public bool HasRoute(int roamingType)
    {
        return _routes.TryGetValue(roamingType, out var route) && route.IsLive;
    }

    /// <summary>
    /// 打开路由，并把一个实体作为参数带给目标端：实体连同它下面跟随序列化的组件被复制一份发过去，
    /// 目标端在 <see cref="TerminusLifecycle.OnCreate"/> / <see cref="TerminusLifecycle.OnTakeover"/> 里用
    /// Entity.Deserialize&lt;T&gt;(terminus.Scene, args) 还原。本端的实体不受影响，仍由调用方管理。
    /// </summary>
    /// <param name="roamingType">漫游类型，不能为 0。</param>
    /// <param name="scenePeerId">目标 Scene 的地址。</param>
    /// <param name="args">要带过去的实体，类型必须标了 [EntitySerialize(MemoryPack = true)]，否则抛出异常。</param>
    /// <returns>0 表示成功；其他值为 <see cref="FrameworkErrorCode"/> 中的错误码。</returns>
    public async FTask<uint> OpenRoute(int roamingType, UInt128 scenePeerId, Fantasy.Entitas.Entity args)
    {
        return await OpenRoute(roamingType, scenePeerId, MemoryPack.MemoryPackSerializer.Serialize(args));
    }

    /// <summary>
    /// 打开到目标 Scene 的路由，并在那里建立 roamingType 对应的 Terminus。已经打开时直接返回成功，不会重复请求。
    /// </summary>
    /// <param name="roamingType">漫游类型，不能为 0。</param>
    /// <param name="scenePeerId">目标 Scene 的地址。</param>
    /// <param name="args">随 <see cref="TerminusLifecycle.OnCreate"/> 事件交给目标端业务层的参数（例如创建玩家实体需要的数据），可以为 null。</param>
    /// <returns>0 表示成功；其他值为 <see cref="FrameworkErrorCode"/> 中的错误码。</returns>
    public async FTask<uint> OpenRoute(int roamingType, UInt128 scenePeerId, byte[] args = null)
    {
        ArgumentOutOfRangeException.ThrowIfZero(roamingType);

        if (IsDisposed)
        {
            return FrameworkErrorCode.ErrRoamingClosed;
        }

        if (_routes.TryGetValue(roamingType, out var route))
        {
            if (route.State != RoamingRouteState.Broken)
            {
                return route.IsLive ? FrameworkErrorCode.Success : FrameworkErrorCode.ErrRoamingNotReady;
            }

            // 损坏的路由：丢掉它，按新路由重新打开。
            _routes.Remove(roamingType);

            // 这次改去别的 Scene：原 Scene 上的 Terminus 可能还在（例如传送超时后它原样保留），
            // 之后再没有路由指向它，不在这里通知的话它会永远留在那里，以后也传送不回去。
            if (route.ScenePeerId != scenePeerId)
            {
                CloseAbandoned(Scene, route.ScenePeerId, RoamingId, PeerId).Coroutine();
            }

            route.Return();
        }

        route = ObjectPool<RoamingRoute>.Rent();
        route.RoamingType = roamingType;
        route.ScenePeerId = scenePeerId;
        route.State = RoamingRouteState.Opening;
        _routes.Add(roamingType, route);

        // 等待期间上下文可能被关闭并清空字段，后面要用的值先取出来。
        var scene = Scene;
        var roamingId = RoamingId;
        var ownerPeerId = PeerId;

        var request = OpenRouteRequest.Create();
        request.RoamingId = roamingId;
        request.RoamingType = roamingType;
        request.OwnerPeerId = ownerPeerId;
        request.Args = args;

        uint errorCode;

        try
        {
            using var response = (OpenRouteResponse)await scene.PeerMessenger.Call(scenePeerId, request);
            errorCode = response.ErrorCode;
            route.TerminusPeerId = response.TerminusPeerId;
            route.ControlPeerId = response.ControlPeerId;
            route.Version = response.RouteVersion;
        }
        catch
        {
            ReleaseOpening(route);
            throw;
        }

        // 上面的 await 不阻塞 Scene 线程：等目标端响应的这段时间里，CloseRoute 或 CloseAsync
        // （例如玩家在登录过程中掉线）可能已经把这条路由标记为 Closed 并从 _routes 里摘除。
        // 它们不知道目标端有没有建好 Terminus，所以只打标记，收尾留到这里。
        if (route.State != RoamingRouteState.Opening)
        {
            // 目标端已经建好 Terminus 的话要通知它撤销，否则它会永远留在目标 Scene 上。
            // 例外：摘除之后又对同一个目标 Scene 重新 OpenRoute 了，目标端的 Terminus 现在归新路由使用，不能撤销。
            var reopened = _routes.TryGetValue(roamingType, out var current) && current.ScenePeerId == scenePeerId;

            if (errorCode == FrameworkErrorCode.Success && !reopened)
            {
                SendCloseRoute(scene, scenePeerId, roamingId, ownerPeerId).Coroutine();
            }

            route.Return();
            return FrameworkErrorCode.ErrRoamingClosed;
        }

        if (errorCode != FrameworkErrorCode.Success)
        {
            ReleaseOpening(route);
            return errorCode;
        }

        route.State = RoamingRouteState.Active;
        _epoch++;
        return FrameworkErrorCode.Success;
    }

    /// <summary>
    /// 关闭 roamingType 对应的路由并销毁目标端的 Terminus。路由不存在时直接返回成功。
    /// </summary>
    /// <returns>0 表示成功；其他值为目标端返回的错误码。</returns>
    public async FTask<uint> CloseRoute(int roamingType)
    {
        if (!_routes.Remove(roamingType, out var route))
        {
            return FrameworkErrorCode.Success;
        }

        if (route.State == RoamingRouteState.Opening)
        {
            // OpenRoute 还在等结果：这里只做标记，由 OpenRoute 的后续流程通知目标端并归还对象。
            route.State = RoamingRouteState.Closed;
            return FrameworkErrorCode.Success;
        }

        var scene = Scene;
        var scenePeerId = route.ScenePeerId;
        Settle(scene, route, FrameworkErrorCode.ErrRoamingNoRoute);
        route.Return();
        NotifyRouteChanged(roamingType, 0);
        return await SendCloseRoute(scene, scenePeerId, RoamingId, PeerId);
    }

    private void ReleaseOpening(RoamingRoute route)
    {
        if (route.State == RoamingRouteState.Opening)
        {
            _routes.Remove(route.RoamingType);
        }

        route.Return();
    }

    /// <summary>
    /// 撤销一个已经没有路由指向的 Terminus，尽力而为：原 Scene 可能就是因为不在了路由才损坏的，失败时不需要做任何事。
    /// </summary>
    private static async FTask CloseAbandoned(Scene scene, UInt128 scenePeerId, long roamingId, UInt128 ownerPeerId)
    {
        try
        {
            await SendCloseRoute(scene, scenePeerId, roamingId, ownerPeerId);
        }
        catch
        {
            // 见上。
        }
    }

    private static async FTask<uint> SendCloseRoute(Scene scene, UInt128 scenePeerId, long roamingId, UInt128 ownerPeerId)
    {
        var request = CloseRouteRequest.Create();
        request.RoamingId = roamingId;
        request.OwnerPeerId = ownerPeerId;
        using var response = await scene.PeerMessenger.Call(scenePeerId, request);
        return response.ErrorCode;
    }

    #endregion

    #region Message

    /// <summary>
    /// 当前的路由表版本，随地址一起交给 Terminus。
    /// </summary>
    internal uint Epoch => _epoch;

    /// <summary>
    /// 取得 roamingType 当前可用的目标地址；路由正在迁移时等到迁移结束。
    /// </summary>
    /// <returns>Error 为 0 表示成功；否则是路由不可用的原因。</returns>
    internal async FTask<(uint Error, UInt128 PeerId)> ResolveAsync(int roamingType)
    {
        for (;;)
        {
            if (IsDisposed)
            {
                return (FrameworkErrorCode.ErrRoamingClosed, 0);
            }

            if (!_routes.TryGetValue(roamingType, out var route))
            {
                return (FrameworkErrorCode.ErrRoamingNoRoute, 0);
            }

            switch (route.State)
            {
                case RoamingRouteState.Active:
                {
                    return (FrameworkErrorCode.Success, route.TerminusPeerId);
                }
                case RoamingRouteState.Migrating:
                {
                    // 迁移结束（提交、取消或路由损坏）时被唤醒，然后重新看一遍状态。
                    var waiter = FTask.Create();
                    route.Waiters.Add(waiter);
                    await waiter;
                    continue;
                }
                case RoamingRouteState.Broken:
                {
                    return (FrameworkErrorCode.ErrRoamingRouteBroken, 0);
                }
                default:
                {
                    return (FrameworkErrorCode.ErrRoamingNotReady, 0);
                }
            }
        }
    }

    /// <summary>
    /// 把客户端的一个漫游包按路由转给目标端：消息体不反序列化。不接管 parsed 的所有权。
    /// </summary>
    internal void ForwardFromClient(Session session, int roamingType, NetworkPackStream parsed)
    {
        var scene = Scene;
        var opCode = parsed.ProtocolCode;
        // 单向消息不登记等待，也不回任何东西。
        var rpcId = parsed.OpCodeIdStruct.Protocol == Network.Message.OpCodeType.OuterRoamingRequest ? parsed.RpcId : 0;

        if (!_routes.TryGetValue(roamingType, out var route))
        {
            scene.MessageDispatcher.SendFailRoamingResponse(session, opCode, FrameworkErrorCode.ErrRoamingNoRoute, rpcId);
            return;
        }

        switch (route.State)
        {
            case RoamingRouteState.Active:
            {
                var peerId = route.TerminusPeerId;
                var forwardRpcId = rpcId == 0 ? 0 : scene.PeerMessenger.AddForward(session, rpcId, opCode, peerId);
                scene.PeerMessenger.Post(peerId, RoamingPacket.RepackInner(parsed, forwardRpcId, peerId));
                return;
            }
            case RoamingRouteState.Migrating:
            {
                if (route.Pending.Count >= Config.Roaming.MaxPendingPackets)
                {
                    Break(route, RoamingRouteBrokenReason.QueueOverflow);
                    scene.MessageDispatcher.SendFailRoamingResponse(session, opCode, FrameworkErrorCode.ErrRoamingRouteBroken, rpcId);
                    return;
                }

                // 目标地址要等迁移结束才知道，放行时再填。
                var forwardRpcId = rpcId == 0 ? 0 : scene.PeerMessenger.AddForward(session, rpcId, opCode, route.TerminusPeerId);
                route.Pending.Add(RoamingPacket.RepackInner(parsed, forwardRpcId, 0));
                return;
            }
            case RoamingRouteState.Broken:
            {
                scene.MessageDispatcher.SendFailRoamingResponse(session, opCode, FrameworkErrorCode.ErrRoamingRouteBroken, rpcId);
                return;
            }
            default:
            {
                scene.MessageDispatcher.SendFailRoamingResponse(session, opCode, FrameworkErrorCode.ErrRoamingNotReady, rpcId);
                return;
            }
        }
    }

    /// <summary>
    /// 把目标端发给客户端的一个包转给当前的 Session；客户端离线时丢弃。不接管 parsed 的所有权。
    /// </summary>
    internal void ForwardToClient(NetworkPackStream parsed)
    {
        Session?.Send(RoamingPacket.RepackOuter(parsed, 0));
    }

    /// <summary>
    /// 向消息的 roamingType 对应的 Terminus 发送一条单向消息，不回执。路由不可用时消息被丢弃；路由正在迁移时等迁移结束再发。
    /// </summary>
    public void Send<T>(T message) where T : IPeerRoamingMessage
    {
        SendAsync(message).Coroutine();
    }

    private async FTask SendAsync<T>(T message) where T : IPeerRoamingMessage
    {
        var scene = Scene;
        var error = FrameworkErrorCode.ErrRoamingClosed;
        UInt128 peerId = 0;

        if (!IsDisposed)
        {
            // 路由可用时这里同步完成，消息按调用顺序发出。
            (error, peerId) = await ResolveAsync(message.RoamingType);
        }

        if (error != FrameworkErrorCode.Success)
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
    /// 向请求的 roamingType 对应的 Terminus 发起调用；路由正在迁移时等迁移结束再发。
    /// </summary>
    /// <returns>目标端的响应；路由不可用时返回带错误码的响应。</returns>
    public async FTask<IPeerResponse> Call<T>(T request) where T : IPeerRoamingRequest
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        var scene = Scene;
        var opCode = request.OpCode();
        var (error, peerId) = await ResolveAsync(request.RoamingType);

        if (error == FrameworkErrorCode.Success)
        {
            return await scene.PeerMessenger.Call(peerId, request);
        }

        if (request.AutoReturn)
        {
            request.Dispose();
        }

        return scene.MessageDispatcher.CreateFailRoamingResponse(opCode, error);
    }

    /// <summary>
    /// 把一条路由的新地址告诉这个上下文的其他 Terminus；peerId 为 0 表示这个地址暂时或永久不可用。
    /// </summary>
    private void NotifyRouteChanged(int roamingType, UInt128 peerId)
    {
        var epoch = ++_epoch;

        foreach (var other in _routes.Values)
        {
            if (other.RoamingType == roamingType || !other.IsLive)
            {
                continue;
            }

            var message = RouteChangedMessage.Create();
            message.RoamingType = roamingType;
            message.TerminusPeerId = peerId;
            message.Epoch = epoch;
            message.OwnerPeerId = PeerId;
            Notify(Scene, other.ControlPeerId, message);
        }
    }

    /// <summary>
    /// 发送一条控制通知，不关心结果。
    /// </summary>
    internal static void Notify<T>(Scene scene, UInt128 peerId, T message) where T : IPeerMessage
    {
        NotifyAsync(scene, peerId, message).Coroutine();
    }

    internal static async FTask NotifyAsync<T>(Scene scene, UInt128 peerId, T message) where T : IPeerMessage
    {
        try
        {
            await scene.PeerMessenger.Send(peerId, message);
        }
        catch
        {
            // 通知是尽力而为的：对端已经不在时会收到错误回执，这里不需要做任何事。
        }
    }

    #endregion

    #region Migrate

    /// <summary>
    /// 目标端要更换地址了（传送，或者更换关联的实体）：暂停这条路由的转发，并沿转发用的同一条连接发出消息。
    /// </summary>
    internal uint BeginMigrate(int roamingType, uint version)
    {
        if (!_routes.TryGetValue(roamingType, out var route))
        {
            return FrameworkErrorCode.ErrRoamingNoRoute;
        }

        if (route.State != RoamingRouteState.Active || route.Version != version)
        {
            return FrameworkErrorCode.ErrRoamingVersionMismatch;
        }

        var scene = Scene;
        route.State = RoamingRouteState.Migrating;
        route.MigrateTimerId = scene.TimerScheduler.OnceTimer(Config.Roaming.MigrateTimeout, () =>
        {
            // 路由离开 Migrating 时定时器就会被取消，这里再核对一次只是为了稳妥。
            if (_routes.TryGetValue(roamingType, out var current) && ReferenceEquals(current, route) &&
                route.State == RoamingRouteState.Migrating && route.Version == version)
            {
                route.MigrateTimerId = 0;
                Break(route, RoamingRouteBrokenReason.MigrateTimeout);
            }
        });

        // 其他 Terminus 缓存的地址作废：它们再发消息时会来查询，并等到迁移结束。
        NotifyRouteChanged(roamingType, 0);

        // 转发的消息走同一条连接：目标端收到它时，此前转发的消息一定都已经到达。
        var barrier = MigrateBarrierMessage.Create();
        barrier.RouteVersion = version;
        Notify(scene, route.ControlPeerId, barrier);
        return FrameworkErrorCode.Success;
    }

    /// <summary>
    /// 迁移完成：切换到新地址并按序放行排队的包。
    /// </summary>
    internal uint CommitMigrate(int roamingType, uint version, UInt128 terminusPeerId, UInt128 controlPeerId, UInt128 scenePeerId, out uint newVersion)
    {
        newVersion = 0;

        if (!_routes.TryGetValue(roamingType, out var route) || route.State != RoamingRouteState.Migrating || route.Version != version)
        {
            return FrameworkErrorCode.ErrRoamingVersionMismatch;
        }

        route.TerminusPeerId = terminusPeerId;
        route.ControlPeerId = controlPeerId;
        route.ScenePeerId = scenePeerId;
        route.Version = newVersion = version + 1;
        Resume(route);
        return FrameworkErrorCode.Success;
    }

    /// <summary>
    /// 迁移取消：地址不变，按序放行排队的包。
    /// </summary>
    internal void AbortMigrate(int roamingType, uint version)
    {
        if (_routes.TryGetValue(roamingType, out var route) && route.State == RoamingRouteState.Migrating && route.Version == version)
        {
            Resume(route);
        }
    }

    private void Resume(RoamingRoute route)
    {
        var scene = Scene;
        var peerId = route.TerminusPeerId;
        route.State = RoamingRouteState.Active;

        if (route.MigrateTimerId != 0)
        {
            scene.TimerScheduler.Remove(ref route.MigrateTimerId);
        }

        foreach (var packed in route.Pending)
        {
            RoamingPacket.SetPeerId(packed, peerId);
            scene.PeerMessenger.Post(peerId, packed);
        }

        route.Pending.Clear();
        NotifyRouteChanged(route.RoamingType, peerId);
        Wake(route);
    }

    /// <summary>
    /// 结束一条路由上所有悬而未决的事情：取消迁移定时器，让排队的请求失败，唤醒等待迁移结束的调用方。
    /// 路由不在迁移中时什么也不做。
    /// </summary>
    private static void Settle(Scene scene, RoamingRoute route, uint error)
    {
        if (route.MigrateTimerId != 0)
        {
            scene.TimerScheduler.Remove(ref route.MigrateTimerId);
        }

        foreach (var packed in route.Pending)
        {
            var rpcId = RoamingPacket.GetRpcId(packed);

            if (rpcId != 0)
            {
                scene.PeerMessenger.FailForward(rpcId, error);
            }

            packed.Return();
        }

        route.Pending.Clear();
        Wake(route);
    }

    private static void Wake(RoamingRoute route)
    {
        if (route.Waiters.Count == 0)
        {
            return;
        }

        var waiters = route.Waiters.ToArray();
        route.Waiters.Clear();

        foreach (var waiter in waiters)
        {
            waiter.SetResult();
        }
    }

    #endregion

    #region Broken

    /// <summary>
    /// 把一条路由标记为损坏：它指向的 Terminus 已经不可达。路由留在表里，直到业务层重新 OpenRoute 或 CloseRoute。
    /// </summary>
    private void Break(RoamingRoute route, RoamingRouteBrokenReason reason)
    {
        if (!route.IsLive)
        {
            return;
        }

        var scene = Scene;
        var roamingType = route.RoamingType;
        route.State = RoamingRouteState.Broken;
        Settle(scene, route, FrameworkErrorCode.ErrRoamingRouteBroken);
        NotifyRouteChanged(roamingType, 0);
        scene.RoamingScheduler.Lifecycle(roamingType).OnRouteBroken(this, reason).Coroutine();
    }

    /// <summary>
    /// 目标端自己关闭了 Terminus。
    /// </summary>
    internal void OnTerminusClosed(int roamingType, UInt128 controlPeerId)
    {
        // 核对地址：迟到的通知不能把后来重新打开的路由标成损坏。
        if (_routes.TryGetValue(roamingType, out var route) && route.ControlPeerId == controlPeerId)
        {
            Break(route, RoamingRouteBrokenReason.TerminusClosed);
        }
    }

    /// <summary>
    /// 到某个 Scene 的连接断开了：指向它的路由全部视为损坏。
    /// </summary>
    internal void OnPeerSessionClosed(uint sceneId)
    {
        // 事件处理器可能同步地修改路由表，先把受影响的路由找齐。
        using var _ = ListPool<RoamingRoute>.Rent(out var affected);

        foreach (var route in _routes.Values)
        {
            if (route.IsLive && PeerIdStruct.GetSceneId(route.ScenePeerId) == sceneId)
            {
                affected.Add(route);
            }
        }

        foreach (var route in affected)
        {
            Break(route, RoamingRouteBrokenReason.SceneDisconnected);
        }
    }

    #endregion

    #region Session

    /// <summary>
    /// 绑定到一个 Session：顶号，或者客户端在保活期内重连。原 Session 只解除绑定，不会被断开。
    /// </summary>
    internal void Rebind(Session session)
    {
        var resumed = Session == null;
        Detach();

        if (_keepAliveTimerId != 0)
        {
            Scene.TimerScheduler.Remove(ref _keepAliveTimerId);
        }

        Attach(session);

        if (!resumed)
        {
            return;
        }

        // 客户端重连：路由一条都没变，只通知各个 Terminus，由业务层决定是否给客户端补发状态。
        foreach (var route in _routes.Values)
        {
            if (route.IsLive)
            {
                Notify(Scene, route.ControlPeerId, ResumeMessage.Create());
            }
        }
    }

    internal void OnSessionClosed()
    {
        if (KeepAliveMs <= 0)
        {
            Close();
            return;
        }

        // 保活期内不通知任何目标端：路由照常有效，只是发给客户端的消息会被丢弃。
        Detach();
        _keepAliveTimerId = Scene.TimerScheduler.OnceTimer(KeepAliveMs, Close);
    }

    /// <summary>
    /// 这条路由的 Terminus 被另一个上下文接管了（玩家从别的 Gate 登录）。
    /// </summary>
    internal void OnEvicted(int roamingType, UInt128 controlPeerId)
    {
        if (!_routes.TryGetValue(roamingType, out var route) || !route.IsLive || route.ControlPeerId != controlPeerId)
        {
            return;
        }

        // 只在本地摘除：Terminus 现在属于新的上下文，不能再向目标端发 CloseRoute。
        var scene = Scene;
        _routes.Remove(roamingType);
        Settle(scene, route, FrameworkErrorCode.ErrRoamingNoRoute);
        route.Return();
        NotifyRouteChanged(roamingType, 0);
        scene.RoamingScheduler.Lifecycle(roamingType).OnEvicted(this).Coroutine();

        // 最后一条路由也被接管：这个上下文已经没有存在的意义，连同还连着的旧 Session 一起关掉。
        if (!IsDisposed && _routes.Count == 0)
        {
            var session = Session;
            Close();
            session?.Dispose();
        }
    }

    private void Attach(Session session)
    {
        Session = session;
        session.RoamingContext = this;
    }

    private void Detach()
    {
        if (Session == null)
        {
            return;
        }

        Session.RoamingContext = null;
        Session = null;
    }

    #endregion

    #region Close

    /// <summary>
    /// 关闭上下文并等待全部目标端确认断开。
    /// </summary>
    /// <remarks>
    /// 本地状态在方法返回前就已经清理完：解除 Session 绑定、从 Scene 中移除、向每个目标 Scene 发出 CloseRoute。
    /// 等待的只是目标端的确认。可重复调用。
    /// </remarks>
    public async FTask CloseAsync()
    {
        if (IsDisposed)
        {
            return;
        }

        var scene = Scene;
        var roamingId = RoamingId;
        var ownerPeerId = PeerId;

        Detach();

        if (_keepAliveTimerId != 0)
        {
            scene.TimerScheduler.Remove(ref _keepAliveTimerId);
        }

        scene.RoamingScheduler.Remove(this);
        scene.RemoveEntity(this, false);
        PeerId = 0;
        Scene = null;

        if (_routes.Count == 0)
        {
            return;
        }

        using var _ = ListPool<FTask<uint>>.Rent(out var closing);

        foreach (var route in _routes.Values)
        {
            if (route.State == RoamingRouteState.Opening)
            {
                // 由 OpenRoute 的后续流程通知目标端并归还对象。
                route.State = RoamingRouteState.Closed;
                continue;
            }

            Settle(scene, route, FrameworkErrorCode.ErrRoamingClosed);
            closing.Add(SendCloseRoute(scene, route.ScenePeerId, roamingId, ownerPeerId));
            route.Return();
        }

        _routes.Clear();

        foreach (var close in closing)
        {
            try
            {
                await close;
            }
            catch (Exception e)
            {
                // 一个目标端失败不能影响其余目标端的清理。
                Log.Error(e);
            }
        }
    }

    /// <summary>
    /// 关闭上下文，不等待目标端确认。可重复调用。
    /// </summary>
    public void Close()
    {
        CloseAsync().Coroutine();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Close();
    }

    #endregion
}
