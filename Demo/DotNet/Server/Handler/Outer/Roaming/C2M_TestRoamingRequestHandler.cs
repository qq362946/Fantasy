using Fantasy.Network;
using Fantasy.Roaming;
using Fantasy.Tasks;

namespace Fantasy.Handler;

/// <summary>
/// 客户端经 Gate 漫游到 Map 的请求。
/// Tag 为 "transfer" 时把 Terminus 传送到另一个 Map；其他 Tag 原样带回，
/// 回复格式为 "处理它的 Map 编号|RoamingId|Tag"，客户端据此确认消息落在了哪个 Map。
/// </summary>
[Message("Map")]
public sealed class C2M_TestRoamingRequestHandler : RoamingRPC<Terminus, C2M_TestRoamingRequest, M2C_TestRoamingResponse>
{
    protected override async FTask Run(Terminus terminus, C2M_TestRoamingRequest request, M2C_TestRoamingResponse response, Action reply)
    {
        var sceneId = terminus.Scene.SceneConfigId;

        if (request.Tag != "transfer")
        {
            Log.Debug($"[Map {sceneId}] 收到漫游请求 Tag:{request.Tag}");
            response.Tag = $"{sceneId}|{terminus.RoamingId}|{request.Tag}";
            return;
        }

        // 找到另一个 Map，把 Terminus 传送过去。
        var target = Config.Server.GetSceneBySceneType("Map").First(x => x.Id != sceneId);
        Log.Debug($"[Map {sceneId}] 收到传送请求，目标 Map {target.Id}");
        response.ErrorCode = await terminus.Transfer(target.PeerId);
        response.Tag = $"{sceneId}->{target.Id}";
        Log.Debug($"[Map {sceneId}] 传送结束，结果:{response.ErrorCode}");
    }
}
