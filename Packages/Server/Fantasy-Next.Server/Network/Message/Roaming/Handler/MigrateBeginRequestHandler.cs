using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

/// <summary>
/// Terminus 要传送了，请求源端暂停这条路由。
/// </summary>
[Message]
internal sealed class MigrateBeginRequestHandler : PeerRPC<RoamingContext, MigrateBeginRequest, MigrateBeginResponse>
{
    protected override async FTask Run(RoamingContext context, MigrateBeginRequest request, MigrateBeginResponse response, Action reply)
    {
        response.ErrorCode = context.BeginMigrate(request.RoamingType, request.RouteVersion);
        await FTask.CompletedTask;
    }
}