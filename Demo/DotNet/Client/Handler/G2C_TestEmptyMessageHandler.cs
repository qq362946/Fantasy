using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Handler;

/// <summary>
/// 接收 Gate 主动推来的 G2C_TestEmptyMessage。例子在等推送前放一个 Waiter 进来，收到时完成它。
/// </summary>
[Message]
public sealed class G2C_TestEmptyMessageHandler : Message<G2C_TestEmptyMessage>
{
    public static TaskCompletionSource? Waiter;

    protected override async FTask Run(Session session, G2C_TestEmptyMessage message)
    {
        Waiter?.TrySetResult();
        await FTask.CompletedTask;
    }
}
