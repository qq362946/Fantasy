using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Handler;

[Message("Gate")]
public sealed class C2G_TestEnumMessageHandler : Message<C2G_TestEnumMessage>
{
    protected override async FTask Run(Session session, C2G_TestEnumMessage message)
    {
        var state = session.GetComponent<DemoState>() ?? session.AddComponent<DemoState>();
        state.LastEnumMessage = $"{message.Code}|{message.Message}|{message.State}";
        await FTask.CompletedTask;
    }
}
