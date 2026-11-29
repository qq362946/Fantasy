using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

/// <summary>
/// 传送没有成功，Terminus 留在原地。
/// </summary>
[Message]
internal sealed class MigrateAbortMessageHandler : Peer<RoamingContext, MigrateAbortMessage>
{
    protected override async FTask Run(RoamingContext context, MigrateAbortMessage message)
    {
        context.AbortMigrate(message.RoamingType, message.RouteVersion);
        await FTask.CompletedTask;
    }
}