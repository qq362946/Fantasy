using Fantasy.Stream;

namespace Fantasy.Network.Message;

public interface INetworkMessageScheduler
{
    void Scheduler(Session session, NetworkPackStream packStream);
}