namespace Fantasy;

[AttributeUsage(AttributeTargets.Class)]
public sealed class EventAttribute : System.Attribute
{
    public string Scene { get; }

    public EventAttribute() { }
    
    public EventAttribute(string scene)
    {
        Scene = scene;
    }
}