namespace Fantasy.Network;

/// <summary>
/// 标记网络协议。未指定 Scene 的协议适用于所有 Scene。
/// 多个 Scene 用逗号分隔，如 "Gate,Map"。
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class NetworkProtocolAttribute : System.Attribute
{
    public string Scene { get; }

    public NetworkProtocolAttribute() { }
    
    public NetworkProtocolAttribute(string scene)
    {
        Scene = scene;
    }
}