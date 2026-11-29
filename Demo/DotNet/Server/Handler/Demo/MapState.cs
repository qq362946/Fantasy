using Fantasy.Entitas;

namespace Fantasy.Handler;

/// <summary>
/// 挂在 Map Scene 上的地图数据，由 MapSceneLifecycle.OnCreate 准备。按 Scene 保存的状态放在组件上，不放在生命周期类的字段里。
/// </summary>
public sealed class MapState : Entity
{
    public string MapData;
}
