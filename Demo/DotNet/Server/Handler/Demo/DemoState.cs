using Fantasy.Entitas;

namespace Fantasy.Handler;

/// <summary>
/// 挂在 Gate 的 Session 上，记录单向消息的检查结果；客户端再用 C2G_TestRequest("result:xxx") 取回。
/// 单向消息没有回包，所以只能这样把服务器看到的内容交还给客户端核对。
/// </summary>
public sealed class DemoState : Entity
{
    public string LastMessage;
    public string LastEnumMessage;
}
