using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Handler;

[Message("Map")]
public sealed class G2M_TestEmptyMessageHandler : Peer<Scene, G2M_TestEmptyMessage>
{
    protected override async FTask Run(Scene scene, G2M_TestEmptyMessage message)
    {
        Log.Debug($"[Map {scene.SceneConfigId}] 收到 Gate 发来的内部单向消息 G2M_TestEmptyMessage");
        await FTask.CompletedTask;
    }
}