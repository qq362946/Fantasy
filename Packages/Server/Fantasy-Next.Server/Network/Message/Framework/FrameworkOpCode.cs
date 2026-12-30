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
        
    public const uint PeerMessage = 1;
    public const uint PeerRequest = 2;
    public const uint PeerResponse = 3;
        
    public const uint PeerRoamingMessage = 4;
    public const uint PeerRoamingRequest = 5;
    public const uint PeerRoamingResponse = 6;

    public const uint RoamingBroadcast = 7;
}

public static class FrameworkOpCode
{
    // ProtocolScope.Outer
    public const uint HandshakeRequest = 2113929217;                          // new OpCodeIdStruct(OuterHandshakeRequest = 252, 1)
    public const uint HandshakeResponse = 2122317825;                         // new OpCodeIdStruct(OuterHandshakeResponse = 253, 1)
    public const uint PingRequest = 2130706433;                              // new OpCodeIdStruct(OuterPingRequest = 254, 1)
    public const uint PingResponse = 2139095041;                              // new OpCodeIdStruct(OuterPingResponse = 255, 1)
    
    // ProtocolScope.Inner
    public const uint DefaultPeerResponse = 2172649473;                       // new OpCodeIdStruct(PeerResponse = 3, 1)
    
    // Roaming：漫游系统的内部控制协议，各自的用途和字段说明见 FrameworkMessage.cs 里同名的类。
    public const uint OpenRouteRequest = 2164260866;                        // new OpCodeIdStruct(PeerRequest = 2, 2)
    public const uint OpenRouteResponse = 2172649474;                       // new OpCodeIdStruct(PeerResponse = 3, 2)
    public const uint CloseRouteRequest = 2164260867;                      // new OpCodeIdStruct(PeerRequest = 2, 3)
    public const uint CloseRouteResponse = 2172649475;                     // new OpCodeIdStruct(PeerResponse = 3, 3)
    public const uint ResolveRouteRequest = 2164260868;                    // new OpCodeIdStruct(PeerRequest = 2, 4)
    public const uint ResolveRouteResponse = 2172649476;                   // new OpCodeIdStruct(PeerResponse = 3, 4)
    public const uint RouteChangedMessage = 2155872257;                    // new OpCodeIdStruct(PeerMessage = 1, 1)
    public const uint ResumeMessage = 2155872258;                          // new OpCodeIdStruct(PeerMessage = 1, 2)
    public const uint EvictedMessage = 2155872259;                         // new OpCodeIdStruct(PeerMessage = 1, 3)
    public const uint TerminusClosedMessage = 2155872260;                  // new OpCodeIdStruct(PeerMessage = 1, 4)
    public const uint MigrateBarrierMessage = 2155872261;                  // new OpCodeIdStruct(PeerMessage = 1, 5)
    public const uint MigrateAbortMessage = 2155872262;                    // new OpCodeIdStruct(PeerMessage = 1, 6)
    public const uint MigrateBeginRequest = 2164260869;                    // new OpCodeIdStruct(PeerRequest = 2, 5)
    public const uint MigrateBeginResponse = 2172649477;                   // new OpCodeIdStruct(PeerResponse = 3, 5)
    public const uint TransferRequest = 2164260870;                        // new OpCodeIdStruct(PeerRequest = 2, 6)
    public const uint TransferResponse = 2172649478;                       // new OpCodeIdStruct(PeerResponse = 3, 6)
    public const uint MigrateCommitRequest = 2164260871;                   // new OpCodeIdStruct(PeerRequest = 2, 7)
    public const uint MigrateCommitResponse = 2172649479;                  // new OpCodeIdStruct(PeerResponse = 3, 7)
    // 跨 Gate 广播：不是一条可反序列化的消息，包体格式见 RoamingBroadcast。
    public const uint RoamingBroadcast = 2206203905;                       // new OpCodeIdStruct(RoamingBroadcast = 7, 1)
}
