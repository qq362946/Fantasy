using Fantasy.Network;
using Fantasy.Roaming;
using Fantasy.Tasks;

namespace Fantasy.Handler;

/// <summary>
/// 客户端经 Gate 漫游到 Map 的单向消息。单向消息没有回复，
/// 所以 Map 收到后用 Terminus.SendToClient 推一条 M2C_TestRoamingPushMessage 回去，Tag 为 "Map 编号|RoamingId"。
/// </summary>
[Message("Map")]
public sealed class C2M_TestRoamingMessageHandler : Roaming<Terminus, C2M_TestRoamingMessage>
{
    protected override async FTask Run(Terminus terminus, C2M_TestRoamingMessage message)
    {
        Log.Debug($"[Map {terminus.Scene.SceneConfigId}] 收到漫游单向消息，RoamingId:{terminus.RoamingId}");
        var push = M2C_TestRoamingPushMessage.Create();
        push.Tag = $"{terminus.Scene.SceneConfigId}|{terminus.RoamingId}";
        terminus.SendToClient(push);
        await FTask.CompletedTask;
    }
}
