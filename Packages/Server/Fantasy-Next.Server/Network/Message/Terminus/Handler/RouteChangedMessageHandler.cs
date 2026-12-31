using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

/// <summary>
/// 源端通知：同一个 roamingId 的另一条路由的地址变了。
/// </summary>
[Message]
internal sealed class RouteChangedMessageHandler : Peer<Terminus, RouteChangedMessage>
{
    protected override async FTask Run(Terminus terminus, RouteChangedMessage message)
    {
        terminus.OnRouteChanged(message.OwnerPeerId, message.RoamingType, message.TerminusPeerId, message.Epoch);
        await FTask.CompletedTask;
    }
}