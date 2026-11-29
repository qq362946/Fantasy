using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

/// <summary>
/// 新 Scene 已经接住 Terminus，提交新地址。
/// </summary>
[Message]
internal sealed class MigrateCommitRequestHandler : PeerRPC<RoamingContext, MigrateCommitRequest, MigrateCommitResponse>
{
    protected override async FTask Run(RoamingContext context, MigrateCommitRequest request, MigrateCommitResponse response, Action reply)
    {
        response.ErrorCode = context.CommitMigrate(request.RoamingType, request.RouteVersion, request.TerminusPeerId, request.ControlPeerId, request.ScenePeerId, out var version);
        response.RouteVersion = version;
        await FTask.CompletedTask;
    }
}