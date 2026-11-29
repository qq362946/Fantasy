using Fantasy.Network.Message;

namespace Fantasy.ProtocolExport;

public interface IOpCodeTypeHandler
{
    protected const int Start = 10000;
    
    ref uint GetCounterValue(string interfaceType);
    uint GetOpCodeType(string interfaceType);
}

public sealed class OuterOpCodeTypeHandler : IOpCodeTypeHandler
{
    private uint _outerMessage = IOpCodeTypeHandler.Start;
    private uint _outerRequest = IOpCodeTypeHandler.Start;
    private uint _outerResponse = IOpCodeTypeHandler.Start;
    
    private uint _outerRoamingMessage = IOpCodeTypeHandler.Start;
    private uint _outerRoamingRequest = IOpCodeTypeHandler.Start;
    private uint _outerRoamingResponse = IOpCodeTypeHandler.Start;
    
    public uint GetOpCodeType(string interfaceType)
    {
        switch (interfaceType)
        {
            case "IMessage":
            {
                return OpCodeType.OuterMessage;
            }
            case "IRequest":
            {
                return OpCodeType.OuterRequest;
            }
            case "IResponse":
            {
                return OpCodeType.OuterResponse;
            }
            case "IRoamingMessage":
            {
                return OpCodeType.OuterRoamingMessage;
            }
            case "IRoamingRequest":
            {
                return OpCodeType.OuterRoamingRequest;
            }
            case "IRoamingResponse":
            {
                return OpCodeType.OuterRoamingResponse;
            }
            default:
            {
                throw new InvalidOperationException($"Unsupported interface type: {interfaceType}");
            }
        }
    }

    public ref uint GetCounterValue(string interfaceType)
    {
        switch (interfaceType)
        {
            case "IMessage":
            {
                return ref _outerMessage;
            }
            case "IRequest":
            {
                return ref _outerRequest;
            }
            case "IResponse":
            {
                return ref _outerResponse;
            }
            case "IRoamingMessage":
            {
                return ref _outerRoamingMessage;
            }
            case "IRoamingRequest":
            {
                return ref _outerRoamingRequest;
            }
            case "IRoamingResponse":
            {
                return ref _outerRoamingResponse;
            }
            default:
            {
                throw new InvalidOperationException($"Unsupported interface type: {interfaceType}");
            }
        }
    }
}

public sealed class InnerOpCodeTypeHandler : IOpCodeTypeHandler
{
    private uint _peerMessage = IOpCodeTypeHandler.Start;
    private uint _peerRequest = IOpCodeTypeHandler.Start;
    private uint _peerResponse = IOpCodeTypeHandler.Start;
    
    private uint _peerRoamingMessage = IOpCodeTypeHandler.Start;
    private uint _peerRoamingRequest = IOpCodeTypeHandler.Start;
    private uint _peerRoamingResponse = IOpCodeTypeHandler.Start;
    
    public uint GetOpCodeType(string interfaceType)
    {
        switch (interfaceType)
        {
            case "IPeerMessage":
            {
                return OpCodeType.PeerMessage;
            }
            case "IPeerRequest":
            {
                return OpCodeType.PeerRequest;
            }
            case "IPeerResponse":
            {
                return OpCodeType.PeerResponse;
            }
            case "IPeerRoamingMessage":
            {
                return OpCodeType.PeerRoamingMessage;
            }
            case "IPeerRoamingRequest":
            {
                return OpCodeType.PeerRoamingRequest;
            }
            case "IPeerRoamingResponse":
            {
                return OpCodeType.PeerRoamingResponse;
            }
            default:
            {
                throw new InvalidOperationException($"Unsupported interface type: {interfaceType}");
            }
        }
    }
    
    public ref uint GetCounterValue(string interfaceType)
    {
        switch (interfaceType)
        {
            case "IPeerMessage":
            {
                return ref _peerMessage;
            }
            case "IPeerRequest":
            {
                return ref _peerRequest;
            }
            case "IPeerResponse":
            {
                return ref _peerResponse;
            }
            case "IPeerRoamingMessage":
            {
                return ref _peerRoamingMessage;
            }
            case "IPeerRoamingRequest":
            {
                return ref _peerRoamingRequest;
            }
            case "IPeerRoamingResponse":
            {
                return ref _peerRoamingResponse;
            }
            default:
            {
                throw new InvalidOperationException($"Unsupported interface type: {interfaceType}");
            }
        }
    }
}