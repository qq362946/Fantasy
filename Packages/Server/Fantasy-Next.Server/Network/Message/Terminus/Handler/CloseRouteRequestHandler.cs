using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

[Message]
internal sealed class CloseRouteRequestHandler : PeerRPC<Scene, CloseRouteRequest, CloseRouteResponse>
{
    protected override FTask Run(Scene scene, CloseRouteRequest request, CloseRouteResponse response, Action reply)
    {
        return scene.TerminusScheduler.CloseRoute(request.RoamingId, request.OwnerPeerId);
    }
}