using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

[Message]
internal sealed class OpenRouteRequestHandler : PeerRPC<Scene, OpenRouteRequest, OpenRouteResponse>
{
    protected override async FTask Run(Scene scene, OpenRouteRequest request, OpenRouteResponse response, Action reply)
    {
        var (errorCode, terminus) = await scene.TerminusScheduler.OpenRoute(request.RoamingId, request.RoamingType, request.OwnerPeerId, request.Args);

        if (errorCode != FrameworkErrorCode.Success)
        {
            response.ErrorCode = errorCode;
            return;
        }

        response.TerminusPeerId = terminus.TargetPeerId;
        response.ControlPeerId = terminus.PeerId;
        response.RouteVersion = terminus.RouteVersion;
    }
}