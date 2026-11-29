using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Handler;

/// <summary>
/// 最简单的消息处理器：客户端发来的单向消息，没有字段、不用回复。
/// </summary>
[Message("Gate")]
public sealed class C2G_TestEmptyMessageHandler : Message<C2G_TestEmptyMessage>
{
    protected override async FTask Run(Session session, C2G_TestEmptyMessage message)
    {
        Log.Debug($"[Gate] 收到 C2G_TestEmptyMessage");
        await FTask.CompletedTask;
    }
}
