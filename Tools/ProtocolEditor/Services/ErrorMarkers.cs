using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace Fantasy.ProtocolEditor.Services;

/// <summary>
/// 在出错的行下面画红色波浪线。
/// </summary>
public sealed class ErrorMarkers : IBackgroundRenderer
{
    private static readonly IPen Pen = new Pen(new SolidColorBrush(Color.Parse("#F75464")), 1.2);
    private readonly List<TextSegment> _segments = [];

    public KnownLayer Layer => KnownLayer.Selection;

    public void Set(TextDocument? document, IEnumerable<int> lines)
    {
        _segments.Clear();
        if (document == null)
        {
            return;
        }

        foreach (var number in lines.Where(n => n > 0 && n <= document.LineCount))
        {
            var line = document.GetLineByNumber(number);
            var text = document.GetText(line);
            var indent = text.Length - text.TrimStart().Length;
            var length = Math.Max(1, text.Trim().Length);
            _segments.Add(new TextSegment { StartOffset = line.Offset + indent, Length = length });
        }
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (!textView.VisualLinesValid || textView.Document == null)
        {
            return;
        }

        foreach (var segment in _segments.Where(s => s.EndOffset <= textView.Document.TextLength))
        {
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
            {
                var geometry = new StreamGeometry();
                using (var context = geometry.Open())
                {
                    var y = rect.Bottom - 1;
                    context.BeginFigure(new Point(rect.Left, y), false);
                    for (var x = rect.Left; x < rect.Right; x += 4)
                    {
                        context.LineTo(new Point(x + 2, y + 2));
                        context.LineTo(new Point(x + 4, y));
                    }
                }

                drawingContext.DrawGeometry(null, Pen, geometry);
            }
        }
    }
}
