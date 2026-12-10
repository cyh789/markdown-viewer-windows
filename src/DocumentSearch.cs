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
    // Keep only integer match offsets in the UI. Construct a TextRange only on demand.
    public List<int> FindOffsets(string query)
    {
        var matches = new List<int>();
        if (string.IsNullOrWhiteSpace(query)) return matches;
        for (int offset = 0; offset <= text.Length - query.Length;)
        {
            int found = text.IndexOf(query, offset, StringComparison.OrdinalIgnoreCase);
            if (found < 0) break;
            if (SegmentIndex(found) >= 0 && SegmentIndex(found + query.Length - 1) >= 0) matches.Add(found);
            offset = found + Math.Max(query.Length, 1);
        }
        return matches;
    }

    public TextRange? RangeAt(int offset, int length)
    {
        if (offset < 0 || length <= 0 || offset > text.Length - length) return null;
        var start = At(offset);
        var end = At(offset + length - 1)?.GetPositionAtOffset(1);
        return start is not null && end is not null ? new(start, end) : null;
    }

    // Preserve the existing test-facing API.
    public List<TextRange> Find(string query) =>
        FindOffsets(query).Select(offset => RangeAt(offset, query.Length)).OfType<TextRange>().ToList();

    private TextPointer? At(int index)
    {
        int position = SegmentIndex(index);
        if (position < 0) return null;
        var segment = segments[position];
        return segment.Start.GetPositionAtOffset(index - segment.Offset);
    }

    private int SegmentIndex(int index)
    {
        int low = 0, high = segments.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            var segment = segments[middle];
            if (index < segment.Offset) high = middle - 1;
            else if (index >= segment.Offset + segment.Length) low = middle + 1;
            else return middle;
        }
        return -1;
    }
}
