using Fantasy.Network;
using LightProto;
using MemoryPack;
// ReSharper disable CheckNamespace

namespace Fantasy;

[ProtoContract]
[NetworkProtocol]
public partial class PingResponse : IResponse
{
    [ProtoIgnore]
    public bool IsRented { get; set; }

    [ProtoIgnore]
    public bool AutoReturn { get; private set; }
    
    [ProtoMember(1)]
    public long RpcId { get; set; }
    [ProtoMember(2)]
    public uint ErrorCode { get; set; }
    [ProtoMember(3)]
    public long Now;
    
    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.PingResponse;
    }
    
    public void Dispose()
    {
        // TODO release managed resources here
    }
}

[MemoryPackable]
[NetworkProtocol]
public sealed partial class PeerResponse : IPeerResponse
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;
    
    public static PeerResponse Create(bool autoReturn = true)
    {
        var message = ObjectPool<PeerResponse>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.DefaultPeerResponse;
    }
    
    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        ErrorCode = 0;
        AutoReturn = true;
        ObjectPool<PeerResponse>.Return(this);
    }

    public uint ErrorCode { get; set; }
}

/// <summary>
/// 打开路由：请求目标 Scene 为一个 roamingId 建立 Terminus。
/// 方向：源端（Gate）的 RoamingContext → 目标 Scene。由 <c>RoamingContext.OpenRoute</c> 发出。
/// 目标端的处理：这个 roamingId 还没有 Terminus 时创建一个；已经有并且归属相同时直接返回（幂等）；
/// 已经有但归属不同时视为接管（玩家从另一个 Gate 登录），换归属并用 <see cref="EvictedMessage"/> 通知原归属。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class OpenRouteRequest : IPeerRequest
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    [MemoryPackIgnore]
    public OpenRouteResponse ResponseType { get; set; }

    /// <summary>
    /// 业务层定义的稳定身份。
    /// </summary>
    public long RoamingId { get; set; }

    /// <summary>
    /// 这条路由的漫游类型。
    /// </summary>
    public int RoamingType { get; set; }

    /// <summary>
    /// 发起方 RoamingContext 的地址。Terminus 记下它作为归属：之后给客户端的推送、各种通知都发往这里，来自其他归属的控制消息会被忽略。
    /// </summary>
    public UInt128 OwnerPeerId { get; set; }

    /// <summary>
    /// 交给目标端业务层的参数，原样出现在 TerminusLifecycle.OnCreate 事件里；可以为 null。
    /// </summary>
    public byte[] Args { get; set; }

    public static OpenRouteRequest Create(bool autoReturn = true)
    {
        var message = ObjectPool<OpenRouteRequest>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.OpenRouteRequest;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        RoamingId = 0;
        RoamingType = 0;
        OwnerPeerId = 0;
        Args = null;
        AutoReturn = true;
        ObjectPool<OpenRouteRequest>.Return(this);
    }
}

/// <summary>
/// <see cref="OpenRouteRequest"/> 的响应：告诉源端这条路由该往哪里发消息。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class OpenRouteResponse : IPeerResponse
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    /// <summary>
    /// 0 表示成功；其他值为 <see cref="FrameworkErrorCode"/> 中的错误码。
    /// </summary>
    public uint ErrorCode { get; set; }

    /// <summary>
    /// 业务消息的目标地址：Terminus 关联的实体；没有关联实体时就是 Terminus 自身。
    /// </summary>
    public UInt128 TerminusPeerId { get; set; }

    /// <summary>
    /// 路由地址的版本号。Terminus 每传送一次或更换一次关联实体加 1，迁移相关的消息用它识别过期的请求。
    /// </summary>
    public uint RouteVersion { get; set; }

    /// <summary>
    /// Terminus 自身的地址。框架的控制消息（重连通知、地址变化通知）发往这里，而不是关联的实体。
    /// </summary>
    public UInt128 ControlPeerId { get; set; }

    public static OpenRouteResponse Create(bool autoReturn = true)
    {
        var message = ObjectPool<OpenRouteResponse>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.OpenRouteResponse;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        ErrorCode = 0;
        TerminusPeerId = 0;
        RouteVersion = 0;
        ControlPeerId = 0;
        AutoReturn = true;
        ObjectPool<OpenRouteResponse>.Return(this);
    }
}

/// <summary>
/// 关闭路由：请求目标 Scene 销毁一个 roamingId 的 Terminus。
/// 方向：源端（Gate）的 RoamingContext → 目标 Scene。由 <c>RoamingContext.CloseRoute</c> 或上下文关闭时发出。
/// 目标端的处理：Terminus 存在并且归属匹配时，发布 TerminusLifecycle.OnDispose（原因 RouteClosed）后销毁；
/// 不存在或归属不匹配时什么都不做并返回成功，所以迟到的、来自旧归属的请求不会误删已被接管的 Terminus。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class CloseRouteRequest : IPeerRequest
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    [MemoryPackIgnore]
    public CloseRouteResponse ResponseType { get; set; }

    /// <summary>
    /// 业务层定义的稳定身份。
    /// </summary>
    public long RoamingId { get; set; }

    /// <summary>
    /// 发起方 RoamingContext 的地址，用来核对归属。
    /// </summary>
    public UInt128 OwnerPeerId { get; set; }

    public static CloseRouteRequest Create(bool autoReturn = true)
    {
        var message = ObjectPool<CloseRouteRequest>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.CloseRouteRequest;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        RoamingId = 0;
        OwnerPeerId = 0;
        AutoReturn = true;
        ObjectPool<CloseRouteRequest>.Return(this);
    }
}

/// <summary>
/// <see cref="CloseRouteRequest"/> 的响应。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class CloseRouteResponse : IPeerResponse
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    /// <summary>
    /// 0 表示成功；其他值为 <see cref="FrameworkErrorCode"/> 中的错误码。
    /// </summary>
    public uint ErrorCode { get; set; }

    public static CloseRouteResponse Create(bool autoReturn = true)
    {
        var message = ObjectPool<CloseRouteResponse>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.CloseRouteResponse;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        ErrorCode = 0;
        AutoReturn = true;
        ObjectPool<CloseRouteResponse>.Return(this);
    }
}

/// <summary>
/// 查询地址：Terminus 向源端询问同一个 roamingId 在另一个 roamingType 上的目标地址。
/// 方向：Terminus → 它归属的 RoamingContext。Terminus 之间是直连的，第一次给某个 roamingType 发消息前查询一次，之后使用缓存。
/// 源端的处理：路由可用时立即返回地址；路由正在迁移时等到迁移结束再返回，所以查询方总能拿到迁移之后的地址。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class ResolveRouteRequest : IPeerRequest
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    [MemoryPackIgnore]
    public ResolveRouteResponse ResponseType { get; set; }

    /// <summary>
    /// 要查询的漫游类型。
    /// </summary>
    public int RoamingType { get; set; }

    public static ResolveRouteRequest Create(bool autoReturn = true)
    {
        var message = ObjectPool<ResolveRouteRequest>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.ResolveRouteRequest;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        RoamingType = 0;
        AutoReturn = true;
        ObjectPool<ResolveRouteRequest>.Return(this);
    }
}

/// <summary>
/// <see cref="ResolveRouteRequest"/> 的响应。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class ResolveRouteResponse : IPeerResponse
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    /// <summary>
    /// 0 表示成功；没有这条路由、路由还在打开或已经损坏时为对应的错误码。
    /// </summary>
    public uint ErrorCode { get; set; }

    /// <summary>
    /// 目标地址；失败时为 0。
    /// </summary>
    public UInt128 TerminusPeerId { get; set; }

    /// <summary>
    /// 源端路由表的版本。它和 <see cref="RouteChangedMessage"/> 走的是两条连接，到达顺序没有保证，Terminus 用这个值丢弃较旧的那一个。
    /// </summary>
    public uint Epoch { get; set; }

    public static ResolveRouteResponse Create(bool autoReturn = true)
    {
        var message = ObjectPool<ResolveRouteResponse>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.ResolveRouteResponse;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        ErrorCode = 0;
        TerminusPeerId = 0;
        Epoch = 0;
        AutoReturn = true;
        ObjectPool<ResolveRouteResponse>.Return(this);
    }
}

/// <summary>
/// 地址变化通知：告诉一个 Terminus，同一个 roamingId 的另一条路由的地址变了。
/// 方向：RoamingContext → 它名下其余每条路由的 Terminus。
/// 发出的时机：路由被关闭、损坏、被接管，或开始迁移时（地址作废）；迁移提交或取消后（给出新地址）。
/// 作用是让直连的 Terminus 不必等到发送失败才发现缓存的地址已经过期。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class RouteChangedMessage : IPeerMessage
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    /// <summary>
    /// 地址发生变化的那条路由的漫游类型。
    /// </summary>
    public int RoamingType { get; set; }

    /// <summary>
    /// 新的目标地址；0 表示这个地址暂时或永久不可用，下次发送前需要重新查询。
    /// </summary>
    public UInt128 TerminusPeerId { get; set; }

    /// <summary>
    /// 源端路由表的版本，含义同 <see cref="ResolveRouteResponse.Epoch"/>。
    /// </summary>
    public uint Epoch { get; set; }

    /// <summary>
    /// 发出这条通知的 RoamingContext。Epoch 是每个上下文各自计数的，Terminus 只认当前归属发来的通知。
    /// </summary>
    public UInt128 OwnerPeerId { get; set; }

    public static RouteChangedMessage Create(bool autoReturn = true)
    {
        var message = ObjectPool<RouteChangedMessage>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.RouteChangedMessage;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        RoamingType = 0;
        TerminusPeerId = 0;
        Epoch = 0;
        OwnerPeerId = 0;
        AutoReturn = true;
        ObjectPool<RouteChangedMessage>.Return(this);
    }
}

/// <summary>
/// 重连通知：客户端在保活期内重新连上了。
/// 方向：RoamingContext → 它名下每条路由的 Terminus。
/// 路由本身没有任何变化；目标端收到后发布 TerminusLifecycle.OnResume，业务层通常在那里给客户端补发全量状态。没有字段。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class ResumeMessage : IPeerMessage
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    public static ResumeMessage Create(bool autoReturn = true)
    {
        var message = ObjectPool<ResumeMessage>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.ResumeMessage;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        AutoReturn = true;
        ObjectPool<ResumeMessage>.Return(this);
    }
}

/// <summary>
/// 接管通知：告诉一个 RoamingContext，它的一条路由指向的 Terminus 已经被另一个 RoamingContext 接管了。
/// 方向：目标 Scene → 原归属的 RoamingContext。玩家从另一个 Gate 登录、新 Gate 对同一个 roamingId 发来 <see cref="OpenRouteRequest"/> 时发出。
/// 原归属的处理：只在本地摘除这条路由（不再发 CloseRoute，Terminus 现在属于别人），调用 RoamingLifecycle.OnEvicted；
/// 最后一条路由也被接管后，关闭上下文并断开还连着的旧 Session。
/// 这是尽力而为的通知：原归属所在的进程可能已经不在了，发送方不等待回执。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class EvictedMessage : IPeerMessage
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    /// <summary>
    /// 被接管的路由的漫游类型。
    /// </summary>
    public int RoamingType { get; set; }

    /// <summary>
    /// 被接管的 Terminus 自身的地址。原归属用它核对：路由已经重新打开过、指向别的 Terminus 时，这条通知会被忽略。
    /// </summary>
    public UInt128 ControlPeerId { get; set; }

    public static EvictedMessage Create(bool autoReturn = true)
    {
        var message = ObjectPool<EvictedMessage>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.EvictedMessage;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        RoamingType = 0;
        ControlPeerId = 0;
        AutoReturn = true;
        ObjectPool<EvictedMessage>.Return(this);
    }
}

/// <summary>
/// 关闭通知：目标端自己关闭了 Terminus。
/// 方向：目标 Scene → Terminus 归属的 RoamingContext。
/// 发出的时机：业务层调用了 Terminus 的 Dispose / CloseAsync、关联的实体被销毁，或者目标 Scene 正在关闭。
/// 源端的处理：把对应的路由标记为损坏，调用 RoamingLifecycle.OnRouteBroken（原因 TerminusClosed）。源端发起的关闭不会收到这条消息。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class TerminusClosedMessage : IPeerMessage
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    /// <summary>
    /// 被关闭的 Terminus 的漫游类型。
    /// </summary>
    public int RoamingType { get; set; }

    /// <summary>
    /// 被关闭的 Terminus 自身的地址。源端用它核对：路由已经重新打开过时，这条迟到的通知会被忽略。
    /// </summary>
    public UInt128 ControlPeerId { get; set; }

    public static TerminusClosedMessage Create(bool autoReturn = true)
    {
        var message = ObjectPool<TerminusClosedMessage>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.TerminusClosedMessage;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        RoamingType = 0;
        ControlPeerId = 0;
        AutoReturn = true;
        ObjectPool<TerminusClosedMessage>.Return(this);
    }
}

/// <summary>
/// 迁移开始：Terminus 准备更换地址（传送到另一个 Scene，或更换关联的实体），请求源端暂停这条路由。
/// 方向：Terminus → 它归属的 RoamingContext。迁移的第一步。
/// 源端的处理：把路由置为迁移中，之后发往它的消息先排队；启动超时定时器；
/// 然后沿转发消息用的同一条连接发出 <see cref="MigrateBarrierMessage"/>。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class MigrateBeginRequest : IPeerRequest
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    [MemoryPackIgnore]
    public MigrateBeginResponse ResponseType { get; set; }

    /// <summary>
    /// 要迁移的路由的漫游类型。
    /// </summary>
    public int RoamingType { get; set; }

    /// <summary>
    /// Terminus 当前的路由版本号。和源端记录的不一致时请求被拒绝。
    /// </summary>
    public uint RouteVersion { get; set; }

    public static MigrateBeginRequest Create(bool autoReturn = true)
    {
        var message = ObjectPool<MigrateBeginRequest>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.MigrateBeginRequest;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        RoamingType = 0;
        RouteVersion = 0;
        AutoReturn = true;
        ObjectPool<MigrateBeginRequest>.Return(this);
    }
}

/// <summary>
/// <see cref="MigrateBeginRequest"/> 的响应。只表示源端是否接受了暂停；Terminus 还要等到 <see cref="MigrateBarrierMessage"/> 才能继续。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class MigrateBeginResponse : IPeerResponse
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    /// <summary>
    /// 0 表示成功；其他值为 <see cref="FrameworkErrorCode"/> 中的错误码。
    /// </summary>
    public uint ErrorCode { get; set; }

    public static MigrateBeginResponse Create(bool autoReturn = true)
    {
        var message = ObjectPool<MigrateBeginResponse>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.MigrateBeginResponse;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        ErrorCode = 0;
        AutoReturn = true;
        ObjectPool<MigrateBeginResponse>.Return(this);
    }
}

/// <summary>
/// 标记“在这之前转发的消息都已经发出”。
/// 方向：RoamingContext → Terminus。源端接受 <see cref="MigrateBeginRequest"/> 后发出。
/// 它和转发给 Terminus 的消息走同一条连接，所以 Terminus 收到它时，暂停之前转发的消息一定都已经到达。
/// Terminus 等到它之后才开始真正的迁移，这样迁移前的消息不会落到已经搬走的 Terminus 上。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class MigrateBarrierMessage : IPeerMessage
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    /// <summary>
    /// 这次迁移对应的路由版本号，用来忽略上一次迁移迟到的。
    /// </summary>
    public uint RouteVersion { get; set; }

    public static MigrateBarrierMessage Create(bool autoReturn = true)
    {
        var message = ObjectPool<MigrateBarrierMessage>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.MigrateBarrierMessage;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        RouteVersion = 0;
        AutoReturn = true;
        ObjectPool<MigrateBarrierMessage>.Return(this);
    }
}

/// <summary>
/// 传送：把一个 Terminus 交给另一个 Scene。
/// 方向：旧 Scene 上的 Terminus → 新 Scene。Terminus 收到、发布完 TerminusLifecycle.OnTransferOut 之后发出。
/// 新 Scene 的处理：创建 Terminus，调用 TerminusLifecycle.OnTransferIn，然后用 <see cref="MigrateCommitRequest"/> 向源端提交新地址；
/// 提交成功才返回成功，否则撤销刚建的 Terminus 并返回错误，旧 Scene 上的 Terminus 原样保留。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class TransferRequest : IPeerRequest
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    [MemoryPackIgnore]
    public TransferResponse ResponseType { get; set; }

    /// <summary>
    /// 业务层定义的稳定身份。
    /// </summary>
    public long RoamingId { get; set; }

    /// <summary>
    /// 这个 Terminus 的漫游类型。
    /// </summary>
    public int RoamingType { get; set; }

    /// <summary>
    /// Terminus 归属的 RoamingContext 的地址，传送前后不变。
    /// </summary>
    public UInt128 OwnerPeerId { get; set; }

    /// <summary>
    /// 传送前的路由版本号，新 Scene 提交新地址时带回给源端。
    /// </summary>
    public uint RouteVersion { get; set; }

    /// <summary>
    /// 业务层要带到新 Scene 的数据，由 TerminusLifecycle.OnTransferOut 写入、新 Scene 的 TerminusLifecycle.OnTransferIn 读取；可以为 null。
    /// </summary>
    public byte[] Payload { get; set; }

    /// <summary>
    /// 绑定的实体（连同它的组件）序列化后的数据：实体标了 [EntitySerialize(Transfer = true)] 时由框架带到新 Scene 还原并重新绑定；否则为 null。
    /// </summary>
    public byte[] Entity { get; set; }

    /// <summary>
    /// 带过去的实体在新 Scene 重新绑定时使用的 AutoDisposeEntity。
    /// </summary>
    public bool AutoDisposeEntity { get; set; }

    public static TransferRequest Create(bool autoReturn = true)
    {
        var message = ObjectPool<TransferRequest>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.TransferRequest;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        RoamingId = 0;
        RoamingType = 0;
        OwnerPeerId = 0;
        RouteVersion = 0;
        Payload = null;
        Entity = null;
        AutoDisposeEntity = false;
        AutoReturn = true;
        ObjectPool<TransferRequest>.Return(this);
    }
}

/// <summary>
/// <see cref="TransferRequest"/> 的响应。成功表示新 Scene 已经建好 Terminus，并且源端已经切换到新地址。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class TransferResponse : IPeerResponse
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    /// <summary>
    /// 0 表示成功；其他值为 <see cref="FrameworkErrorCode"/> 中的错误码。
    /// </summary>
    public uint ErrorCode { get; set; }

    public static TransferResponse Create(bool autoReturn = true)
    {
        var message = ObjectPool<TransferResponse>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.TransferResponse;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        ErrorCode = 0;
        AutoReturn = true;
        ObjectPool<TransferResponse>.Return(this);
    }
}

/// <summary>
/// 迁移提交：把迁移后的新地址交给源端。
/// 方向：迁移后的 Terminus → 它归属的 RoamingContext。传送时由新 Scene 上的 Terminus 发出，更换关联实体时由 Terminus 自己发出。
/// 源端的处理：切换到新地址，版本号加 1，按顺序放行迁移期间排队的消息，并把新地址通知其余的 Terminus。
/// 路由已经不在迁移中或版本号对不上时拒绝，发起方据此撤销这次迁移。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class MigrateCommitRequest : IPeerRequest
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    [MemoryPackIgnore]
    public MigrateCommitResponse ResponseType { get; set; }

    /// <summary>
    /// 迁移的路由的漫游类型。
    /// </summary>
    public int RoamingType { get; set; }

    /// <summary>
    /// 迁移前的路由版本号，必须和源端记录的一致。
    /// </summary>
    public uint RouteVersion { get; set; }

    /// <summary>
    /// 新的业务消息目标地址：关联的实体，没有时是 Terminus 自身。
    /// </summary>
    public UInt128 TerminusPeerId { get; set; }

    /// <summary>
    /// Terminus 现在所在的 Scene 的地址。
    /// </summary>
    public UInt128 ScenePeerId { get; set; }

    /// <summary>
    /// Terminus 自身的新地址，框架的控制消息之后发往这里。
    /// </summary>
    public UInt128 ControlPeerId { get; set; }

    public static MigrateCommitRequest Create(bool autoReturn = true)
    {
        var message = ObjectPool<MigrateCommitRequest>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.MigrateCommitRequest;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        RoamingType = 0;
        RouteVersion = 0;
        TerminusPeerId = 0;
        ScenePeerId = 0;
        ControlPeerId = 0;
        AutoReturn = true;
        ObjectPool<MigrateCommitRequest>.Return(this);
    }
}

/// <summary>
/// <see cref="MigrateCommitRequest"/> 的响应。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class MigrateCommitResponse : IPeerResponse
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    /// <summary>
    /// 0 表示成功；其他值为 <see cref="FrameworkErrorCode"/> 中的错误码。
    /// </summary>
    public uint ErrorCode { get; set; }

    /// <summary>
    /// 提交后的路由版本号（迁移前的值加 1），Terminus 记下它用于下一次迁移。
    /// </summary>
    public uint RouteVersion { get; set; }

    public static MigrateCommitResponse Create(bool autoReturn = true)
    {
        var message = ObjectPool<MigrateCommitResponse>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.MigrateCommitResponse;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        ErrorCode = 0;
        RouteVersion = 0;
        AutoReturn = true;
        ObjectPool<MigrateCommitResponse>.Return(this);
    }
}

/// <summary>
/// 迁移取消：Terminus 的迁移没有成功，留在原地，请求源端恢复路由。
/// 方向：Terminus → 它归属的 RoamingContext。
/// 发出的时机：新 Scene 拒绝了传送、等不到、或者更换关联实体的提交失败。
/// 源端的处理：地址和版本号都不变，按顺序把迁移期间排队的消息发回原地址。
/// </summary>
[MemoryPackable]
[NetworkProtocol]
internal sealed partial class MigrateAbortMessage : IPeerMessage
{
    [MemoryPackIgnore]
    public bool IsRented { get; set; }

    [MemoryPackIgnore]
    public bool AutoReturn { get; private set; } = true;

    /// <summary>
    /// 取消迁移的路由的漫游类型。
    /// </summary>
    public int RoamingType { get; set; }

    /// <summary>
    /// 当前的路由版本号，用来忽略过期的取消。
    /// </summary>
    public uint RouteVersion { get; set; }

    public static MigrateAbortMessage Create(bool autoReturn = true)
    {
        var message = ObjectPool<MigrateAbortMessage>.Rent();
        message.AutoReturn = autoReturn;
        return message;
    }

    public uint OpCode()
    {
        return Network.Message.FrameworkOpCode.MigrateAbortMessage;
    }

    public void Dispose()
    {
        if (!IsRented)
        {
            return;
        }

        RoamingType = 0;
        RouteVersion = 0;
        AutoReturn = true;
        ObjectPool<MigrateAbortMessage>.Return(this);
    }
}
