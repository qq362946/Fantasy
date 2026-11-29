using Avalonia.Media;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;

namespace Fantasy.ProtocolEditor.Services;

/// <summary>
/// message 声明行 "// I" 之后的接口补全。
/// </summary>
public sealed class InterfaceCompletion(string text, string template, string description) : ICompletionData
{
    public static readonly InterfaceCompletion[] All =
    [
        new("IMessage", "", "单向消息，没有回应。\n// IMessage"),
        new("IRequest", ",ResponseName", "请求，必须指定一个 IResponse 作为回应。\n// IRequest,ResponseName"),
        new("IResponse", "", "IRequest 的回应，自动带 ErrorCode。\n// IResponse"),
        new("IRoamingMessage", ",RoamingType", "漫游消息，Gate 按 RoamingType 自动转发到对应 Scene。\n// IRoamingMessage,RoamingType"),
        new("IRoamingRequest", ",ResponseName,RoamingType", "漫游请求，Gate 按 RoamingType 自动转发。\n// IRoamingRequest,ResponseName,RoamingType"),
        new("IRoamingResponse", "", "IRoamingRequest 的回应。\n// IRoamingResponse"),
        new("IPeerMessage", "", "服务器之间的单向消息（Inner）。\n// IPeerMessage"),
        new("IPeerRequest", ",ResponseName", "服务器之间的请求（Inner）。\n// IPeerRequest,ResponseName"),
        new("IPeerResponse", "", "IPeerRequest 的回应（Inner）。\n// IPeerResponse"),
        new("IPeerRoamingMessage", ",RoamingType", "服务器内部发给玩家 Terminus 的漫游消息（Inner）。\n// IPeerRoamingMessage,RoamingType"),
        new("IPeerRoamingRequest", ",ResponseName,RoamingType", "服务器内部发给玩家 Terminus 的漫游请求（Inner）。\n// IPeerRoamingRequest,ResponseName,RoamingType"),
        new("IPeerRoamingResponse", "", "IPeerRoamingRequest 的回应（Inner）。\n// IPeerRoamingResponse")
    ];

    public string Text => text;
    public object Content => text;
    public object Description => description;
    public IImage? Image => null;
    public double Priority => 0;

    /// <summary>
    /// 光标在 message 声明行的 "//" 之后、还没写逗号时返回已输入的前缀，否则返回 null。
    /// </summary>
    public static string? PrefixAt(TextDocument document, int offset)
    {
        var line = document.GetLineByOffset(offset);
        var before = document.GetText(line.Offset, offset - line.Offset);
        var comment = before.IndexOf("//", StringComparison.Ordinal);
        if (comment < 0 || !before.TrimStart().StartsWith("message ", StringComparison.Ordinal))
        {
            return null;
        }

        var prefix = before[(comment + 2)..].TrimStart();
        return prefix.StartsWith('I') && !prefix.Contains(',') ? prefix : null;
    }

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        var start = completionSegment.Offset;
        textArea.Document.Replace(completionSegment, text + template);

        if (template.Length == 0)
        {
            textArea.Caret.Offset = start + text.Length;
            return;
        }

        // 选中第一个占位符，直接输入即可替换。
        var placeholderStart = start + text.Length + 1;
        var placeholderLength = template.Split(',')[1].Length;
        textArea.Selection = Selection.Create(textArea, placeholderStart, placeholderStart + placeholderLength);
        textArea.Caret.Offset = placeholderStart + placeholderLength;
    }
}
