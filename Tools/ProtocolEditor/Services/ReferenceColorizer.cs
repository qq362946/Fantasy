using System.Text.RegularExpressions;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace Fantasy.ProtocolEditor.Services;

/// <summary>
/// 给 message 声明行 "// 接口,参数..." 里的参数着色：存在的 Response 消息、RoamingType 用各自的颜色，找不到的保持注释的灰色。
/// 语法高亮只认固定关键字，存在与否要看工作区，所以单独做一层。
/// </summary>
public sealed partial class ReferenceColorizer(Func<string, bool> isMessage, Func<string, bool> isRoamingType) : DocumentColorizingTransformer
{
    private static readonly IBrush MessageBrush = new SolidColorBrush(Color.Parse("#E8BA36"));
    private static readonly IBrush RoamingBrush = new SolidColorBrush(Color.Parse("#2AACB8"));

    // 第 1 组是接口后面的参数部分，例如 ",M2C_TestRoamingResponse,MapRoamingType"。
    [GeneratedRegex(@"^\s*message\s+\S+\s*//\s*I\w+([^/]*)")]
    private static partial Regex DeclarationRegex();

    [GeneratedRegex(@"[\p{L}_][\p{L}\p{N}_]*")]
    private static partial Regex NameRegex();

    protected override void ColorizeLine(DocumentLine line)
    {
        var declaration = DeclarationRegex().Match(CurrentContext.Document.GetText(line));
        if (!declaration.Success)
        {
            return;
        }

        var parameters = declaration.Groups[1];
        foreach (Match name in NameRegex().Matches(parameters.Value))
        {
            var brush = isRoamingType(name.Value) ? RoamingBrush : isMessage(name.Value) ? MessageBrush : null;
            if (brush != null)
            {
                var start = line.Offset + parameters.Index + name.Index;
                ChangeLinePart(start, start + name.Length, element => element.TextRunProperties.SetForegroundBrush(brush));
            }
        }
    }
}
