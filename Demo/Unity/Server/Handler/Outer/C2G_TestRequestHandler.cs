using System.Threading;
using Fantasy.Network;
using Fantasy.Roaming;
using Fantasy.Tasks;

namespace Fantasy.Handler;

/// <summary>
/// 演示用的命令入口：Tag 的格式为 "命令" 或 "命令:参数"，每个命令对应客户端的一个例子。
/// </summary>
[Message("Gate")]
public sealed class C2G_TestRequestHandler : MessageRPC<C2G_TestRequest, G2C_TestResponse>
{
    private static long _roamingId;

    protected override async FTask Run(Session session, C2G_TestRequest request, G2C_TestResponse response, Action reply)
    {
        var tag = request.Tag ?? "";
        var split = tag.IndexOf(':');
        var command = split < 0 ? tag : tag[..split];
        var arg = split < 0 ? "" : tag[(split + 1)..];
        Log.Debug($"[Gate] 收到演示命令 {tag}");

        switch (command)
        {
            // 请求/响应：原样返回参数。
            case "echo":
            {
                response.Tag = arg;
                return;
            }
            // 服务器推送：先推一条消息，再回复。
            case "push":
            {
                session.Send(G2C_TestEmptyMessage.Create());
                response.Tag = "ok";
                return;
            }
            // 取回之前单向消息的检查结果。
            case "result":
            {
                var state = session.GetComponent<DemoState>();
                response.Tag = arg switch
                {
                    "message" => state?.LastMessage,
                    "enum" => state?.LastEnumMessage,
                    _ => null
                };
                return;
            }
            // Gate → Map 内部通信：单向 Send 一条，再 Call 一次并把 Map 的回复带回客户端。
            case "peer":
            {
                var mapPeerId = Config.Server.GetSceneBySceneType("Map")[0].PeerId;
                await session.Scene.Send(mapPeerId, G2M_TestEmptyMessage.Create());
                var mapResponse = (M2G_TestResponse)await session.Scene.Call(mapPeerId, new G2M_TestRequest { Tag = arg });
                response.Tag = mapResponse.Tag;
                return;
            }
            // 打开到 Map 的漫游路由；keepAliveMs = 0 表示客户端断开时立即关闭，演示结束不留残余。
            case "roaming-open":
            {
                var context = await session.BindRoaming(Interlocked.Increment(ref _roamingId), 0);
                var mapPeerId = Config.Server.GetSceneBySceneType("Map")[0].PeerId;
                response.ErrorCode = await context.OpenRoute(RoamingType.MapRoamingType, mapPeerId);
                response.Tag = context.RoamingId.ToString();
                return;
            }
            default:
            {
                response.ErrorCode = 1;
                response.Tag = $"unknown command '{command}'";
                return;
            }
        }
    }
}
