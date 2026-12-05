using System.Text;
using System.Windows.Documents;

namespace MarkdownViewer;

internal sealed class DocumentSearch
{
    private readonly record struct Segment(int Offset, int Length, TextPointer Start);
    private readonly List<Segment> segments = [];
    private readonly string text;
    public DocumentSearch(FlowDocument document)
    {
        var buffer = new StringBuilder();
        var position = document.ContentStart;
        while (position is not null && position.CompareTo(document.ContentEnd) < 0)
        {
            var context = position.GetPointerContext(LogicalDirection.Forward);
            if (context == TextPointerContext.Text)
            {
                var run = position.GetTextInRun(LogicalDirection.Forward);
                segments.Add(new(buffer.Length, run.Length, position));
                buffer.Append(run);
                position = position.GetPositionAtOffset(run.Length);
            }
            else
            {
                if (context == TextPointerContext.ElementEnd && position.Parent is Paragraph)
                    buffer.Append('\n');
                if (context == TextPointerContext.ElementStart && position.GetAdjacentElement(LogicalDirection.Forward) is LineBreak)
                    buffer.Append('\n');
                position = position.GetNextContextPosition(LogicalDirection.Forward);
            }
        }
        text = buffer.ToString();
    }
    public List<TextRange> Find(string query)
    {
        var matches = new List<TextRange>();
        if (string.IsNullOrWhiteSpace(query)) return matches;
        for (int offset = 0; offset <= text.Length - query.Length;)
        {
            int found = text.IndexOf(query, offset, StringComparison.OrdinalIgnoreCase);
            if (found < 0) break;
            var start = At(found);
            var end = At(found + query.Length - 1)?.GetPositionAtOffset(1);
            if (start is not null && end is not null) matches.Add(new(start, end));
            offset = found + Math.Max(query.Length, 1);
        }
        return matches;
    }
    private TextPointer? At(int index)
    {
        int low = 0, high = segments.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            var segment = segments[middle];
            if (index < segment.Offset) high = middle - 1;
            else if (index >= segment.Offset + segment.Length) low = middle + 1;
            else return segment.Start.GetPositionAtOffset(index - segment.Offset);
        }
        return null;
    }
}
