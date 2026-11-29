using System.Threading.Channels;
using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Handler;

/// <summary>
/// 接收 Map 经 Terminus.SendToClient 推来的消息。收到的 Tag 放进队列，例子按顺序取出来核对。
/// </summary>
[Message]
public sealed class M2C_TestRoamingPushMessageHandler : Message<M2C_TestRoamingPushMessage>
{
    public static readonly Channel<string> Received = Channel.CreateUnbounded<string>();

    protected override async FTask Run(Session session, M2C_TestRoamingPushMessage message)
    {
        Received.Writer.TryWrite(message.Tag);
        await FTask.CompletedTask;
    }
}
