using Fantasy.Network.Message;
using Fantasy.Stream;
// ReSharper disable CheckNamespace
// ReSharper disable InconsistentNaming

namespace Fantasy.Network;

internal interface IMessageParser : IDisposable
{
    bool Parse(ref Memory<byte> buffer, out NetworkPackStream packStream);
    NetworkPackStream Pack(ref uint rpcId, ref UInt128 peerId, Type messageType, IMessage message);
}