using Fantasy.Assembly;
using Fantasy.Roaming;
using Fantasy.Tasks;

namespace Fantasy.Handler;

/// <summary>
/// Map 上 Terminus 的生命周期回调。Terminus 是"客户端在这个 Map 上的代表"，漫游消息都由它接收。
/// </summary>
[Collectible("Map")]
public sealed class MapTerminusLifecycle : TerminusLifecycle
{
    public override int RoamingType => Fantasy.RoamingType.MapRoamingType;

    protected override FTask OnCreate(Terminus terminus, byte[] args)
    {
        Log.Debug($"[Map {terminus.Scene.SceneConfigId}] 创建 Terminus，RoamingId:{terminus.RoamingId}");
        return base.OnCreate(terminus, args);
    }

    /// <summary>
    /// 传送开始、离开当前 Map 之前调用。此时 Gate 已经暂停这条路由：客户端新发来的漫游消息会在 Gate 排队。
    /// </summary>
    protected override async FTask OnTransferOut(Terminus terminus, UInt128 targetScenePeerId)
    {
        Log.Debug($"[Map {terminus.Scene.SceneConfigId}] 开始传送，RoamingId:{terminus.RoamingId}，路由已暂停");

        // 告诉客户端"传送开始了"，客户端收到后再发消息，就一定是在传送过程中发出的。
        var notice = M2C_TestRoamingPushMessage.Create();
        notice.Tag = "传送开始";
        terminus.SendToClient(notice);

        // 模拟离开前的收尾工作（比如保存数据），让传送持续 1 秒，方便观察消息排队。
        await terminus.Scene.WaitAsync(1000);
        Log.Debug($"[Map {terminus.Scene.SceneConfigId}] 收尾完成，交给目标 Map");
    }

    /// <summary>
    /// 传送成功、在新 Map 上建立 Terminus 后调用。之后 Gate 恢复路由，把排队的消息按顺序发到这里。
    /// </summary>
    protected override FTask OnTransferIn(Terminus terminus, byte[] payload)
    {
        Log.Debug($"[Map {terminus.Scene.SceneConfigId}] 传送进入，RoamingId:{terminus.RoamingId}");
        return base.OnTransferIn(terminus, payload);
    }

    protected override FTask OnDispose(Terminus terminus, TerminusDisposeReason reason)
    {
        Log.Debug($"[Map {terminus.Scene.SceneConfigId}] 销毁 Terminus，RoamingId:{terminus.RoamingId}，原因:{reason}");
        return base.OnDispose(terminus, reason);
    }
}
