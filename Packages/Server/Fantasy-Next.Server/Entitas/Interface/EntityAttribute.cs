namespace Fantasy.Entitas;

/// <summary>
/// 标在实体系统类（AwakeSystem&lt;T&gt;、UpdateSystem&lt;T&gt; 等）上，源码生成器据此注册这个系统，没标的系统不会执行。
/// 实体类本身不需要标：继承 <see cref="Entity"/> 就会被自动发现。
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class EntityAttribute : System.Attribute
{
    /// <summary>
    /// 系统生效的 Scene 类型，多个用逗号分隔（如 "Gate,Map"）；为 null 时对所有 Scene 生效。
    /// </summary>
    public string Scene { get; }

    /// <summary>
    /// 对所有 Scene 生效。
    /// </summary>
    public EntityAttribute() { }

    /// <summary>
    /// 只对指定类型的 Scene 生效。
    /// </summary>
    /// <param name="scene">Scene 类型，即 Fantasy.jsonc 里 Scene 的 type，多个用逗号分隔。</param>
    public EntityAttribute(string scene)
    {
        Scene = scene;
    }
}
