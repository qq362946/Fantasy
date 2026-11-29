using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

/// <summary>
/// 目标端通知：这个上下文的一条路由指向的 Terminus 自己关闭了。
/// </summary>
[Message]
internal sealed class TerminusClosedMessageHandler : Peer<RoamingContext, TerminusClosedMessage>
{
    protected override async FTask Run(RoamingContext context, TerminusClosedMessage message)
    {
        context.OnTerminusClosed(message.RoamingType, message.ControlPeerId);
        await FTask.CompletedTask;
    }
}