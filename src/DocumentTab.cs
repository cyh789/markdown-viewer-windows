using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace MarkdownViewer;

// Only source data and lightweight view state survive a tab switch.
internal sealed class DocumentTab(LoadedDocument loaded)
{
    public LoadedDocument Loaded { get; set; } = loaded;
    public string Path => Loaded.Path;
    public string Title => System.IO.Path.GetFileName(Path);
    public double Zoom { get; set; } = 100;
    public double ScrollOffset { get; set; }
    public string Query { get; set; } = "";
    public bool SearchVisible { get; set; }
    public HashSet<string> CollapsedHeadings { get; } = new(StringComparer.Ordinal);
}

internal sealed class OutlineNode(HeadingEntry heading, string key, bool expanded) : INotifyPropertyChanged
{
    private bool isExpanded = expanded;
    private bool isSelected;
    public HeadingEntry Heading { get; } = heading;
    public string Key { get; } = key;
    public string Text => Heading.Text;
    public List<OutlineNode> Children { get; } = [];
    public OutlineNode? Parent { get; set; }

    public bool IsExpanded
    {
        get => isExpanded;
        set { if (isExpanded != value) { isExpanded = value; Changed(); } }
    }
    public bool IsSelected
    {
        get => isSelected;
        set { if (isSelected != value) { isSelected = value; Changed(); } }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));

    public static List<OutlineNode> Build(IReadOnlyList<HeadingEntry> headings, HashSet<string>? collapsed)
    {
        var roots = new List<OutlineNode>();
        var stack = new Stack<OutlineNode>();
        for (int i = 0; i < headings.Count; i++)
        {
            var heading = headings[i];
            var key = $"{i}:{heading.Id}";
            var node = new OutlineNode(heading, key, !(collapsed?.Contains(key) ?? false));
            while (stack.Count > 0 && stack.Peek().Heading.Level >= heading.Level) stack.Pop();
            if (stack.TryPeek(out var parent)) { node.Parent = parent; parent.Children.Add(node); }
            else roots.Add(node);
            stack.Push(node);
        }
        return roots;
    }

    public static IEnumerable<OutlineNode> Flatten(IEnumerable<OutlineNode> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in Flatten(node.Children)) yield return child;
        }
    }
}
