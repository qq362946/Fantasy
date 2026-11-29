using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Handler;

[Message("Map")]
public sealed class G2M_TestRequestHandler : PeerRPC<Scene, G2M_TestRequest, M2G_TestResponse>
{
    protected override async FTask Run(Scene scene, G2M_TestRequest request, M2G_TestResponse response, Action reply)
    {
        Log.Debug($"[Map {scene.SceneConfigId}] 收到 Gate 发来的内部请求 G2M_TestRequest Tag:{request.Tag}");
        // "lifecycle"：回复 MapSceneLifecycle.OnCreate 准备好的地图数据（例子 11）。
        response.Tag = request.Tag == "lifecycle"
            ? scene.GetComponent<MapState>()?.MapData ?? "MapState is missing"
            : $"{scene.SceneType}:{request.Tag}";
        await FTask.CompletedTask;
    }
}
