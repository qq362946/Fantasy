using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

/// <summary>
/// 源端的消息：在它之前转发的消息都已经到达。
/// </summary>
[Message]
internal sealed class MigrateBarrierMessageHandler : Peer<Terminus, MigrateBarrierMessage>
{
    protected override async FTask Run(Terminus terminus, MigrateBarrierMessage message)
    {
        terminus.OnBarrier(message.RouteVersion);
        await FTask.CompletedTask;
    }
}