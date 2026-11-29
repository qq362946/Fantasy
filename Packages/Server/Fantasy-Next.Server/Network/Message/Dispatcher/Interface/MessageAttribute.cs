namespace Fantasy.Network;

/// <summary>
/// 实现了这个特性代表为网络协议处理器
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class MessageAttribute : System.Attribute
{
    public string Scene { get; }

    public MessageAttribute() { }
    
    public MessageAttribute(string scene)
    {
        Scene = scene;
    }
}