using System.Globalization;
using Fantasy.Network;
using Fantasy.Tasks;

namespace Fantasy.Handler;

/// <summary>
/// 把收到的每个字段拼成一行文本存起来，客户端取回后与发送的值对比，检查序列化是否完整。
/// </summary>
[Message("Gate")]
public sealed class C2G_TestMessageHandler : Message<C2G_TestMessage>
{
    protected override async FTask Run(Session session, C2G_TestMessage message)
    {
        var state = session.GetComponent<DemoState>() ?? session.AddComponent<DemoState>();
        state.LastMessage = Describe(message);
        await FTask.CompletedTask;
    }

    private static string Describe(C2G_TestMessage m)
    {
        static string F(float f) => f.ToString(CultureInfo.InvariantCulture);
        return string.Join(";",
            $"tag={m.Tag}",
            $"ids={string.Join(",", m.Ids)}",
            $"names={string.Join(",", m.Names ?? [])}",
            $"scores={string.Join(",", (m.Scores ?? []).Select(F))}",
            $"data={string.Join(",", m.Data ?? [])}",
            $"model={m.Model?.Tag}",
            $"models={string.Join(",", m.Models.Select(x => x.Tag))}",
            $"attributes={string.Join(",", m.Attributes.OrderBy(x => x.Key).Select(x => $"{x.Key}:{x.Value}"))}",
            $"friends={string.Join(",", m.Friendss.OrderBy(x => x.Key).Select(x => $"{x.Key}:{x.Value.Tag}"))}",
            $"equipments={string.Join(",", m.Equipments.OrderBy(x => x.Key).Select(x => $"{x.Key}:{x.Value}"))}",
            $"position={F(m.Position)}");
    }
}
