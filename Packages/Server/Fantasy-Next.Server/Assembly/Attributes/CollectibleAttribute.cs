namespace Fantasy.Assembly;

/// <summary>
/// 标记一个类由源码生成器收集。运行时通过 <see cref="Fantasy.AssemblyManifest.GetCollectedTypes{TBase}()"/> 和
/// <see cref="Fantasy.AssemblyManifest.CreateCollected{TBase}()"/> 按基类或接口取得，不需要反射扫描。
/// 未指定 Scene 时对所有 Scene 生效；多个 Scene 用逗号分隔，如 "Gate,Map"。
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class CollectibleAttribute : Attribute
{
    public string Scene { get; }

    public CollectibleAttribute() { }

    public CollectibleAttribute(string scene)
    {
        Scene = scene;
    }
}
