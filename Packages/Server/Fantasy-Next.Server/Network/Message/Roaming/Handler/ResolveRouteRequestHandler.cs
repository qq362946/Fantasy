using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

/// <summary>
/// Terminus 向源端查询另一个 roamingType 的地址。
/// </summary>
[Message]
internal sealed class ResolveRouteRequestHandler : PeerRPC<RoamingContext, ResolveRouteRequest, ResolveRouteResponse>
{
    protected override async FTask Run(RoamingContext context, ResolveRouteRequest request, ResolveRouteResponse response, Action reply)
    {
        // 路由正在迁移时会等到迁移结束，查询方因此总能拿到迁移之后的地址。
        var (error, peerId) = await context.ResolveAsync(request.RoamingType);
        response.ErrorCode = error;
        response.TerminusPeerId = peerId;
        response.Epoch = context.Epoch;
    }
}