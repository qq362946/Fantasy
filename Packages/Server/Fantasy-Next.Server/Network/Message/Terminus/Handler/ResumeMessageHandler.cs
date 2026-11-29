using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Roaming;

/// <summary>
/// 源端通知：客户端在保活期内重连了。
/// </summary>
[Message]
internal sealed class ResumeMessageHandler : Peer<Terminus, ResumeMessage>
{
    protected override FTask Run(Terminus terminus, ResumeMessage message)
    {
        return terminus.Scene.TerminusScheduler.Lifecycle(terminus.RoamingType).OnResume(terminus);
    }
}