using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

/// <summary>
/// 另一个 Scene 把 Terminus 传送过来。
/// </summary>
[Message]
internal sealed class TransferRequestHandler : PeerRPC<Scene, TransferRequest, TransferResponse>
{
    protected override async FTask Run(Scene scene, TransferRequest request, TransferResponse response, Action reply)
    {
        response.ErrorCode = await scene.TerminusScheduler.Accept(request.RoamingId, request.RoamingType, request.OwnerPeerId, request.RouteVersion, request.Payload, request.Entity, request.AutoDisposeEntity);
    }
}