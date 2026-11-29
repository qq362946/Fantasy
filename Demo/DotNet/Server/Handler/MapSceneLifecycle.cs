using Fantasy.Assembly;
using Fantasy.Tasks;

namespace Fantasy.Handler;

/// <summary>
/// Map Scene 创建和销毁时的回调。两个方法都在 Map 自己的线程上执行，框架等它们完成：
/// OnCreate 完成之前 Map 不会开始监听、也收不到消息，所以消息处理器里总能拿到准备好的数据。
/// </summary>
[Collectible("Map")]
public sealed class MapSceneLifecycle : SceneLifecycle
{
    protected override async FTask OnCreate(Scene scene)
    {
        // 模拟从数据库或配置里异步加载地图数据。
        await scene.WaitAsync(100);
        scene.AddComponent<MapState>().MapData = $"map data of Map {scene.SceneConfigId}, loaded in OnCreate";
        Log.Debug($"[Map {scene.SceneConfigId}] OnCreate：地图数据已加载");
    }

    protected override async FTask OnDestroy(Scene scene)
    {
        // 这时网络、定时器、数据库都还能用，可以在这里保存数据、通知其他 Scene。
        var state = scene.GetComponent<MapState>();
        await scene.WaitAsync(10);
        Log.Debug($"[Map {scene.SceneConfigId}] OnDestroy：保存 \"{state?.MapData}\"");
    }
}
