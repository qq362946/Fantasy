using Fantasy.Entitas;
using Fantasy.Tasks;

namespace Fantasy;

[EntitySerialize(Database = true)]
public sealed class TestEntity : Entity
{
    public string Name;
    public int Level { get; set; }
    public List<int> Items;
}

public readonly struct EventArgs
{
    
}

public sealed partial class ErrorCode
{
    public const uint Success11 = 0;
}

[Event("Gate")]
public sealed class TestEvent : EventSystem<EventArgs>
{
    protected override void Handler(EventArgs self)
    {
        throw new NotImplementedException();
    }
}

[Event("Gate")]
public sealed class TestEventAsync : AsyncEventSystem<EventArgs>
{
    protected override FTask Handler(EventArgs self)
    {
        throw new NotImplementedException();
    }
}