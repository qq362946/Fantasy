using Fantasy.Stream;

namespace Fantasy.Network.Message;

/// <summary>
/// 单目标直接交出编码包，多目标保留初始引用，直到所有目标提交完毕。
/// </summary>
internal ref struct BroadcastPacket
{
    private readonly IMessage _message;
    private readonly NetworkTarget _target;
    private NetworkPackStream _packet;

    public BroadcastPacket(IMessage message, ProtocolScope scope)
    {
        _message = message;
        _target = scope == ProtocolScope.Outer ? NetworkTarget.Outer : NetworkTarget.Inner;
        try
        {
            Packet.CheckNotification(message.OpCode(), scope);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    // 调用方接管唯一引用。消息仍由本次广播统一归还。
    public readonly NetworkPackStream EncodeSingle(Scene scene, UInt128 peerId = default)
    {
        return Packet.Encode(scene, _target, _message.GetType(), _message, 0, peerId);
    }

    public NetworkPackStream GetPacket(Scene scene)
    {
        return _packet ??= EncodeSingle(scene);
    }

    public void Dispose()
    {
        _packet?.Return();
        if (_message.AutoReturn)
        {
            _message.Dispose();
        }
    }
}
