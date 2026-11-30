namespace Fantasy.Exceptions;

/// <summary>
/// 连接后握手时发现客户端和服务器的协议版本不一致，由 Session.Connect 抛出。
/// </summary>
public class ProtocolVersionMismatchException(uint clientVersion, uint serverVersion)
    : Exception($"Protocol version mismatch. client={clientVersion}, server={serverVersion}")
{
    /// <summary>
    /// 客户端的协议版本。
    /// </summary>
    public uint ClientVersion { get; } = clientVersion;

    /// <summary>
    /// 服务器的协议版本。
    /// </summary>
    public uint ServerVersion { get; } = serverVersion;
}