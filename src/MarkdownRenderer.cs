using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Markdig.Extensions.TaskLists;
using MdTable = Markdig.Extensions.Tables.Table;
using MdRow = Markdig.Extensions.Tables.TableRow;
using MdCell = Markdig.Extensions.Tables.TableCell;
using WpfBlock = System.Windows.Documents.Block;

namespace MarkdownViewer;

internal sealed record HeadingEntry(string Text, int Level, string Id, Paragraph Target)
{
    public Thickness Indent => new((Level - 1) * 12, 0, 0, 0);
}
internal sealed record RenderedDocument(FlowDocument Document, IReadOnlyList<HeadingEntry> Headings)
{
    public IReadOnlyList<MermaidBlock> MermaidBlocks { get; init; } = [];
}

internal sealed class MarkdownRenderer(LoadedDocument source, Action<string> navigate)
{
    private readonly List<HeadingEntry> headings = [];
    private readonly List<MermaidBlock> mermaidBlocks = [];

    public RenderedDocument Render()
    {
        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI, Malgun Gothic"), FontSize = 16,
            PagePadding = new Thickness(36, 26, 36, 44), ColumnWidth = double.PositiveInfinity,
            IsHyphenationEnabled = false, LineHeight = 27
        };
        document.SetResourceReference(TextElement.ForegroundProperty, "Ink");
        foreach (var block in Blocks(source.Syntax)) document.Blocks.Add(block);
        if (document.Blocks.Count == 0) document.Blocks.Add(new Paragraph(new Run("빈 문서입니다.")));
        return new(document, headings) { MermaidBlocks = mermaidBlocks };
    }

    private IEnumerable<WpfBlock> Blocks(ContainerBlock container)
    {
        foreach (var block in container)
        {
            switch (block)
            {
                case HeadingBlock heading:
                    var title = Paragraph(heading.Inline);
                    title.FontSize = heading.Level switch { 1 => 32, 2 => 25, 3 => 21, _ => 18 };
                    title.FontWeight = FontWeights.SemiBold;
                    title.LineHeight = title.FontSize * 1.5;
                    title.Margin = new Thickness(0, heading.Level == 1 ? 0 : 24, 0, 12);
                    if (heading.Level <= 2)
                    {
                        title.BorderThickness = new Thickness(0, 0, 0, 1);
                        title.Padding = new Thickness(0, 0, 0, 10);
                        title.SetResourceReference(WpfBlock.BorderBrushProperty, "Line");
                    }
                    headings.Add(new(new TextRange(title.ContentStart, title.ContentEnd).Text.Trim(), heading.Level, heading.GetAttributes().Id ?? "", title));
                    yield return title;
                    break;
                case ParagraphBlock paragraph:
                    yield return Paragraph(paragraph.Inline);
                    break;
                case ListBlock list:
                    var outputList = new System.Windows.Documents.List
                    {
                        MarkerStyle = list.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                        Margin = new Thickness(0, 4, 0, 12), Padding = new Thickness(26, 0, 0, 0)
                    };
                    if (list.IsOrdered && int.TryParse(list.OrderedStart, out var start) && start > 0) outputList.StartIndex = start;
                    foreach (var child in list.OfType<ListItemBlock>())
                    {
                        var item = new ListItem { Margin = new Thickness(0, 2, 0, 2) };
                        foreach (var nested in Blocks(child)) item.Blocks.Add(nested);
                        outputList.ListItems.Add(item);
                    }
                    yield return outputList;
                    break;
                case QuoteBlock quote:
                    var section = new Section { BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(16, 8, 12, 4), Margin = new Thickness(0, 8, 0, 16) };
                    section.SetResourceReference(WpfBlock.BorderBrushProperty, "Accent");
                    section.SetResourceReference(TextElement.BackgroundProperty, "Surface");
                    foreach (var nested in Blocks(quote)) section.Blocks.Add(nested);
                    yield return section;
                    break;
                case MdTable table:
                    yield return Table(table);
                    break;
                case ThematicBreakBlock:
                    var rule = new Paragraph { BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 14, 0, 18), FontSize = 1, LineHeight = 1 };
                    rule.SetResourceReference(WpfBlock.BorderBrushProperty, "Line");
                    yield return rule;
                    break;
                case FencedCodeBlock mermaidCode when string.Equals(mermaidCode.Info?.Trim(), "mermaid", StringComparison.OrdinalIgnoreCase):
                    var diagram = new MermaidBlock(mermaidCode.Lines.ToString());
                    mermaidBlocks.Add(diagram);
                    yield return new BlockUIContainer(diagram.Panel) { Margin = new Thickness(0, 8, 0, 16) };
                    break;
                case CodeBlock code:
                    var codeSection = new Section { Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 8, 0, 16) };
                    codeSection.SetResourceReference(TextElement.BackgroundProperty, "Code");
                    if (code is FencedCodeBlock fenced && !string.IsNullOrWhiteSpace(fenced.Info))
                    {
                        var label = new Paragraph(new Run(fenced.Info)) { FontSize = 11, Margin = new Thickness(0, 0, 0, 7) };
                        label.SetResourceReference(TextElement.ForegroundProperty, "Muted");
                        codeSection.Blocks.Add(label);
                    }
                    codeSection.Blocks.Add(new Paragraph(new Run(code.Lines.ToString()))
                    {
                        FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 14,
                        LineHeight = 23, Margin = new Thickness(0)
                    });
                    yield return codeSection;
                    break;
                default:
                    // HTML and unsupported extensions are text, never executed.
                    yield return new Paragraph(new Run(Raw(block.Span))) { Margin = new Thickness(0, 0, 0, 12) };
                    break;
            }
        }
    }

    private Paragraph Paragraph(ContainerInline? inline)
    {
        var result = new Paragraph { Margin = new Thickness(0, 0, 0, 12) };
        Append(result.Inlines, inline);
        return result;
    }

    private void Append(InlineCollection target, ContainerInline? container)
    {
        if (container is null) return;
        foreach (var inline in container)
        {
            switch (inline)
            {
                case LiteralInline text: target.Add(new Run(text.Content.ToString())); break;
                case LineBreakInline line: target.Add(line.IsHard ? new LineBreak() : new Run(" ")); break;
                case CodeInline code:
                    var run = new Run(code.Content) { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 14 };
                    run.SetResourceReference(TextElement.BackgroundProperty, "Code");
                    target.Add(run);
                    break;
                case EmphasisInline emphasis:
                    var span = new Span();
                    if (emphasis.DelimiterChar == '~') span.TextDecorations = TextDecorations.Strikethrough;
                    else if (emphasis.DelimiterCount >= 2) span.FontWeight = FontWeights.Bold;
                    else span.FontStyle = FontStyles.Italic;
                    Append(span.Inlines, emphasis);
                    target.Add(span);
                    break;
                case LinkInline link when link.IsImage:
                    target.Add(Image(link));
                    break;
                case LinkInline link:
                    var hyperlink = new Hyperlink { Cursor = System.Windows.Input.Cursors.Hand, ToolTip = link.Url };
                    hyperlink.SetResourceReference(TextElement.ForegroundProperty, "Accent");
                    Append(hyperlink.Inlines, link);
                    var linkUrl = link.Url ?? "";
                    var followLink = navigate;
                    hyperlink.Click += (_, _) => followLink(linkUrl);
                    target.Add(hyperlink);
                    break;
                case AutolinkInline autoLink:
                    var auto = new Hyperlink(new Run(autoLink.Url)) { ToolTip = autoLink.Url };
                    auto.SetResourceReference(TextElement.ForegroundProperty, "Accent");
                    var autoUrl = autoLink.IsEmail ? "mailto:" + autoLink.Url : autoLink.Url;
                    var followAuto = navigate;
                    auto.Click += (_, _) => followAuto(autoUrl);
                    target.Add(auto);
                    break;
                case TaskList task:
                    target.Add(new Run(task.Checked ? "☑ " : "☐ ") { FontFamily = new FontFamily("Segoe UI Symbol"), FontSize = 17 });
                    break;
                case HtmlInline html: target.Add(new Run(html.Tag)); break;
                case ContainerInline nested:
                    Append(target, nested);
                    break;
                default: target.Add(new Run(Raw(inline.Span))); break;
            }
        }
    }

    private System.Windows.Documents.Inline Image(LinkInline link)
    {
        var alt = new Span();
        Append(alt.Inlines, link);
        var caption = new TextRange(alt.ContentStart, alt.ContentEnd).Text;
        var resolved = LinkResolver.Resolve(link.Url ?? "", source.Path, true);
        if (resolved.Kind == LinkKind.LocalImage)
        {
            try
            {
                // Choose the longest dimension to prevent very tall/wide images from
                // bypassing the thumbnail limit. Avoid huge decoded source frames.
                int width, height;
                using (var metadata = File.OpenRead(resolved.Value))
                {
                    var decoder = BitmapDecoder.Create(metadata, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                    width = decoder.Frames[0].PixelWidth;
                    height = decoder.Frames[0].PixelHeight;
                }
                if (width <= 0 || height <= 0 || (long)width * height > 100_000_000)
                    throw new FileFormatException("이미지 크기 제한을 초과했습니다.");
                using var stream = File.OpenRead(resolved.Value);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                if (width >= height && width > 1200) bitmap.DecodePixelWidth = 1200;
                else if (height > 1200) bitmap.DecodePixelHeight = 1200;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                var image = new Image { Source = bitmap, MaxWidth = 480, MaxHeight = 420, Stretch = Stretch.Uniform, ToolTip = caption, Margin = new Thickness(0, 8, 0, 8) };
                System.Windows.Automation.AutomationProperties.SetName(image, caption);
                return new InlineUIContainer(image);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or System.Runtime.InteropServices.COMException or ArgumentException or FileFormatException or IndexOutOfRangeException) { }
        }
        var fallback = new Run($"[이미지: {(string.IsNullOrWhiteSpace(caption) ? link.Url : caption)} — 표시할 수 없음]");
        fallback.SetResourceReference(TextElement.ForegroundProperty, "Muted");
        return fallback;
    }

    private System.Windows.Documents.Table Table(MdTable table)
    {
        var output = new System.Windows.Documents.Table { CellSpacing = 0, Margin = new Thickness(0, 8, 0, 20) };
        int columnCount = table.OfType<MdRow>().Select(r => r.Count).DefaultIfEmpty(1).Max();
        for (int i = 0; i < columnCount; i++) output.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        var group = new TableRowGroup();
        output.RowGroups.Add(group);
        foreach (var row in table.OfType<MdRow>())
        {
            var outputRow = new TableRow();
            if (row.IsHeader) { outputRow.FontWeight = FontWeights.SemiBold; outputRow.SetResourceReference(TextElement.BackgroundProperty, "Surface"); }
            int columnPosition = 0;
            foreach (var cell in row.OfType<MdCell>())
            {
                var outputCell = new TableCell { Padding = new Thickness(12, 8, 12, 6), BorderThickness = new Thickness(0.5), ColumnSpan = Math.Max(1, cell.ColumnSpan) };
                outputCell.SetResourceReference(TableCell.BorderBrushProperty, "Line");
                int columnIndex = cell.ColumnIndex >= 0 ? cell.ColumnIndex : columnPosition;
                if (columnIndex < table.ColumnDefinitions.Count)
                    outputCell.TextAlignment = table.ColumnDefinitions[columnIndex].Alignment?.ToString() switch
                    { "Center" => TextAlignment.Center, "Right" => TextAlignment.Right, _ => TextAlignment.Left };
                foreach (var nested in Blocks(cell)) { nested.Margin = new Thickness(0); outputCell.Blocks.Add(nested); }
                outputRow.Cells.Add(outputCell);
                columnPosition += outputCell.ColumnSpan;
            }
            group.Rows.Add(outputRow);
        }
        return output;
    }

    private string Raw(SourceSpan span) => span.Start >= 0 && span.End >= span.Start && span.End < source.Text.Length
        ? source.Text.Substring(span.Start, span.Length) : "";
}
