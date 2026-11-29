using System;
using Fantasy.Stream;
using Fantasy.Tasks;
// ReSharper disable CheckNamespace

namespace Fantasy.Network
{
    internal interface INetwork : IDisposable
    {
        FTask<bool> Connect(string remoteAddress, int connectTimeout);
        void Send(NetworkPackStream packStream);
        void Send<T>(uint rpcId, T message) where T : IMessage;
    }
}
