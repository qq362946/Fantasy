using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

/// <summary>
/// 目标端通知：这个上下文的一条路由被另一个上下文接管了。
/// </summary>
[Message]
internal sealed class EvictedMessageHandler : Peer<RoamingContext, EvictedMessage>
{
    protected override async FTask Run(RoamingContext context, EvictedMessage message)
    {
        context.OnEvicted(message.RoamingType, message.ControlPeerId);
        await FTask.CompletedTask;
    }
}