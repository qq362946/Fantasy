// ReSharper disable CheckNamespace
namespace Fantasy.Network.Message;

public enum ProtocolScope : byte
{
    Outer = 0,
    Inner = 1
}

public readonly struct OpCodeIdStruct
{
    // OpCodeIdStruct: 1 + 8 + 23 = 32
    // +--------------+----------------------------+-------------------------------
    // | 代表内外网协义 | protocol(8) 最多255种协议类型 | Index(24) 最多8,388,607个协议 |
    // +--------------+----------------------------+-------------------------------

    private const uint IndexMask = 0x007FFFFF;
    private const uint ProtocolMask = 0xFF;
    
    public ProtocolScope Scope { get; }
    public uint Protocol { get; }
    public uint Index { get; }

    public OpCodeIdStruct(ProtocolScope scope, uint protocol, uint index)
    {
        if (scope is not ProtocolScope.Outer and not ProtocolScope.Inner)
        {
            throw new ArgumentOutOfRangeException(nameof(scope), scope, "Unsupported protocol scope.");
        }

        if (protocol > ProtocolMask)
        {
            throw new ArgumentOutOfRangeException(nameof(protocol), protocol, "Protocol must fit in 8 bits.");
        }

        if (index > IndexMask)
        {
            throw new ArgumentOutOfRangeException(nameof(index), index, "Index must fit in 23 bits.");
        }
        
        Scope = scope;
        Protocol = protocol;
        Index = index;
    }

    public static implicit operator uint(OpCodeIdStruct value)
    {
        return ((uint)value.Scope << 31)
               | (value.Protocol << 23)
               | value.Index;
    }

    public static implicit operator OpCodeIdStruct(uint code)
    {
        var scope = (ProtocolScope)(code >> 31);
        var protocol = (code >> 23) & ProtocolMask;
        var index = code & IndexMask;
        
        return new OpCodeIdStruct(scope, protocol, index);
    }
}

public static class OpCodeType
{
    // ProtocolScope.Outer
    
    public const uint OuterMessage = 1; 
    public const uint OuterRequest = 2;
    public const uint OuterResponse = 3;
    
    public const uint OuterRoamingMessage = 4;
    public const uint OuterRoamingRequest = 5;
    public const uint OuterRoamingResponse = 6;

    public const uint OuterHandshakeRequest = 252;
    public const uint OuterHandshakeResponse = 253;

    public const uint OuterPingRequest = 254;
    public const uint OuterPingResponse = 255;
    
    // ProtocolScope.Inner
        
    public const uint InnerMessage  = 1;
    public const uint InnerRequest  = 2;
    public const uint InnerResponse = 3;
        
    public const uint InnerAddressMessage = 4;
    public const uint InnerAddressRequest = 5;
    public const uint InnerAddressResponse = 6;
        
    public const uint InnerRoamingMessage = 7;
    public const uint InnerRoamingRequest = 8;
    public const uint InnerRoamingResponse = 9;
}

public static class OpCode
{
    // ProtocolScope.Outer
    public const uint BenchmarkMessage = 16777215;                            // new OpCodeIdStruct(OuterMessage = 1, 8388607)
    public const uint BenchmarkRequest = 25165823;                            // new OpCodeIdStruct(OuterRequest = 2, 8388607)
    public const uint BenchmarkResponse = 33554431;                           // new OpCodeIdStruct(OuterResponse = 3, 8388607)
    public const uint HandshakeRequest = 2113929217;                          // new OpCodeIdStruct(OuterHandshakeRequest = 252, 1)
    public const uint HandshakeResponse = 2122317825;                         // new OpCodeIdStruct(OuterHandshakeResponse = 253, 1)
    public const uint PingRequest = 2130706433;                              // new OpCodeIdStruct(OuterPingRequest = 254, 1)
    public const uint PingResponse = 2139095041;                              // new OpCodeIdStruct(OuterPingResponse = 255, 1)
    // ProtocolScope.Inner
    public const uint DefaultResponse = 2172649473;                           // new OpCodeIdStruct(InnerResponse = 3, 1)
    public const uint DefaultAddressResponse = 2189426695;                    // new OpCodeIdStruct(InnerAddressResponse = 5, 7)
}
