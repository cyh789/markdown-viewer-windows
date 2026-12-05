using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MarkdownViewer;

internal static class Program
{
    private static readonly List<string> results = [];
    private static string output = "";
    [STAThread]
    private static int Main(string[] args)
    {
        bool smoke = args[0] == "--smoke";
        output = Path.GetFullPath(smoke ? args[3] : args[0]);
        Directory.CreateDirectory(output);
        var app = new App { IsTestMode = true, ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        Theme.Apply(false);
        app.Startup += async (_, _) =>
        {
            try
            {
                if (smoke) results.AddRange(await PackagedSmoke.Run(args[1], args[2], output));
                else await Run();
                app.Shutdown(0);
            }
            catch (Exception ex) { results.Add("FAIL " + ex); Console.Error.WriteLine(ex); app.Shutdown(1); }
            finally { File.WriteAllLines(Path.Combine(output, smoke ? "packaged-smoke-results.txt" : "test-results.txt"), results); }
        };
        return app.Run();
    }
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        results.Add("PASS " + name);
        Console.WriteLine("PASS " + name);
    }
    private static string Text(FlowDocument doc) => new TextRange(doc.ContentStart, doc.ContentEnd).Text;
    private static IEnumerable<DependencyObject> Walk(DependencyObject parent)
    {
        yield return parent;
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            foreach (var descendant in Walk(child)) yield return descendant;
    }
    private static Button Button(MainWindow window, string id) => Walk(window).OfType<Button>().First(b => AutomationProperties.GetAutomationId(b) == id);
    private static void Click(MainWindow window, string id) => Button(window, id).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    private static void Screenshot(MainWindow window, string name)
    {
        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(output, name)); png.Save(file);
    }
    private static async Task Run()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var fixtures = Path.Combine(output, "fixtures 한글");
        Directory.CreateDirectory(fixtures);
        Check(DocumentService.Decode(Encoding.UTF8.GetBytes("한글 📝")).Text == "한글 📝", "UTF-8 including emoji");
        Check(DocumentService.Decode([0xEF, 0xBB, 0xBF, 0x41]).Text == "A", "UTF-8 BOM removed");
        foreach (var encoding in new Encoding[] { Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF32, new UTF32Encoding(true, true) })
        {
            var bytes = encoding.GetPreamble().Concat(encoding.GetBytes("한글 BOM")).ToArray();
            Check(DocumentService.Decode(bytes).Text == "한글 BOM", encoding.WebName + " BOM");
        }
        var cp949 = Encoding.GetEncoding(949).GetBytes("# 한글 문서\n정상 출력");
        Check(DocumentService.Decode(cp949).Text.Contains("정상 출력") && DocumentService.Decode(cp949).EncodingName == "CP949", "CP949 fallback");
        Check(DocumentService.Decode([]).Text == "", "empty bytes");
        var first = Path.Combine(fixtures, "한글 파일.md");
        var second = Path.Combine(fixtures, "다음 문서.markdown");
        var empty = Path.Combine(fixtures, "empty.md");
        await File.WriteAllTextAsync(second, "# 다음 문서\n\n## 돌아가기\n\n돌아가는 내용");
        await File.WriteAllTextAsync(empty, "");
        var cpPath = Path.Combine(fixtures, "CP949.md");
        await File.WriteAllBytesAsync(cpPath, cp949);
        Check(LinkResolver.Resolve("다음%20문서.markdown#돌아가기", first) == new MarkdownViewer.LinkTarget(LinkKind.Markdown, second, "돌아가기"), "relative URL, Korean, spaces and fragment");
        Check(LinkResolver.Resolve(new Uri(second).AbsoluteUri + "#돌아가기", first).Value == second, "file URI");
        Check(LinkResolver.Resolve("#한글-제목", first).Kind == LinkKind.Anchor, "anchor link");
        Check(LinkResolver.Resolve("https://example.org", first).Kind == LinkKind.Web, "web link");
        Check(LinkResolver.Resolve("javascript:alert(1)", first).Kind == LinkKind.Unsupported, "no executable URL");
        Check(LinkResolver.Resolve("https://example.org/a.png", first, true).Kind == LinkKind.Unsupported, "no remote image loading");
        Check(LinkResolver.Resolve("\\\\server\\share\\a.png", first, true).Kind == LinkKind.Unsupported, "no UNC image loading");
        var imagePath = Path.Combine(fixtures, "sample.png");
        var pixel = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[] { 240,100,30,255, 240,100,30,255, 240,100,30,255, 240,100,30,255 }, 8);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(pixel));
        using (var stream = File.Create(imagePath)) encoder.Save(stream);
        const string md = "# 한글 제목\n\n**굵게** *기울임* ~~취소~~ `code`\n\n- 항목\n  - 중첩\n- [x] 완료\n- [ ] 미완료\n\n3. 순서\n4. 다음\n\n> 인용문\n\n| 이름 | 값 |\n| --- | ---: |\n| 한글 | 123 |\n\n```cs\nConsole.WriteLine(1);\n```\n\n![그림](sample.png)\n\n![없는 그림](missing.png)\n\n<div>raw html</div>\n\n```mermaid\ngraph LR\nA-->B\n```\n\n수식 $E = mc^2$\n\n[다음](<다음 문서.markdown#돌아가기>)\n\n검색 **서식** 연결\n\n## 한글 제목\n";
        await File.WriteAllTextAsync(first, md);
        var original = SHA256.HashData(await File.ReadAllBytesAsync(first));
        var loaded = await DocumentService.LoadAsync(first);
        var rendered = new MarkdownRenderer(loaded, _ => { }).Render();
        var nodes = Walk(rendered.Document).ToList();
        var text = Text(rendered.Document);
        Check(rendered.Headings.Count == 2 && rendered.Headings[0].Id == "한글-제목" && rendered.Headings[1].Id != rendered.Headings[0].Id, "headings and unique anchor IDs");
        Check(nodes.OfType<Span>().Any(s => s.FontWeight == FontWeights.Bold) && nodes.OfType<Span>().Any(s => s.FontStyle == FontStyles.Italic), "bold and italic formatting");
        Check(nodes.OfType<Span>().Any(s => s.TextDecorations == TextDecorations.Strikethrough), "strikethrough formatting");
        Check(nodes.OfType<System.Windows.Documents.List>().Count() == 3, "nested and ordered lists");
        Check(nodes.OfType<System.Windows.Documents.List>().Any(l => l.StartIndex == 3), "ordered list starts at 3");
        Check(text.Contains("☑") && text.Contains("☐"), "read-only task markers");
        Check(nodes.OfType<Table>().Single().RowGroups[0].Rows.Count == 2, "table headers and body");
        Check(nodes.OfType<Table>().Single().RowGroups[0].Rows[1].Cells[1].TextAlignment == TextAlignment.Right, "table right alignment");
        Check(text.Contains("Console.WriteLine(1);") && text.Contains("graph LR"), "code and Mermaid source");
        Check(text.Contains("<div>raw html</div>") && text.Contains("$E = mc^2$"), "HTML and math displayed as source");
        Check(nodes.OfType<Image>().Count() == 1 && text.Contains("없는 그림"), "local image and missing-image fallback");
        using (File.Open(imagePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        Check(true, "image handles released after decode");
        var found = new DocumentSearch(rendered.Document).Find("검색 서식 연결");
        Check(found.Count == 1 && found[0].Text == "검색 서식 연결", "search across formatting boundaries");
        Check(new DocumentSearch(rendered.Document).Find("CONSOLE").Count == 1, "case-insensitive search");
        var window = new MainWindow();
        window.Show();
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Check(await window.OpenFileAsync(first), "window opens Korean file path");
        Check(window.Title.Contains("한글 파일.md"), "window title updates");
        var oldDocument = window.Reader.Document;
        Check(!await window.OpenFileAsync(Path.Combine(fixtures, "missing.md")) && ReferenceEquals(oldDocument, window.Reader.Document), "missing file preserves existing document");
        Check(window.ErrorBar.Visibility == Visibility.Visible, "read error displayed");
        Check(!await window.OpenFileAsync(imagePath) && ReferenceEquals(oldDocument, window.Reader.Document), "unsupported file preserves existing document");
        await window.NavigateAsync("#한글-제목");
        Check(window.Outline.SelectedIndex == 0, "anchor navigation selects heading");
        await window.NavigateAsync("다음%20문서.markdown#돌아가기");
        Check(window.CurrentPath == second && window.Outline.SelectedIndex == 1, "relative document link and fragment navigation");
        Check(await window.OpenFileAsync(cpPath) && Text(window.Reader.Document).Contains("정상 출력"), "CP949 document displayed");
        Check(await window.OpenFileAsync(empty) && Text(window.Reader.Document).Contains("빈 문서"), "empty document message");
        var data = new DataObject(DataFormats.FileDrop, new[] { first });
        var drop = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null,
            new object[] { data, DragDropKeyStates.None, DragDropEffects.Copy, window, new Point(400, 300) }, null)!;
        drop.RoutedEvent = DragDrop.PreviewDropEvent;
        window.Reader.RaiseEvent(drop);
        await window.PendingOpen;
        Check(window.CurrentPath == first && drop.Handled, "file-drop routed event opens document");
        Click(window, "Search");
        window.SearchBox.Text = "한글";
        Click(window, "FindNext");
        Check(window.Reader.Selection.Text == "한글" && window.SearchCount.Text.StartsWith("1 /"), "search UI selects match");
        Click(window, "ZoomIn");
        Check(window.Reader.Zoom == 110, "zoom button");
        Click(window, "ZoomOut");
        Click(window, "Theme");
        Check(window.IsDark && ((SolidColorBrush)window.Background).Color == (Color)ColorConverter.ConvertFromString("#171D26"), "dark theme updates resources");
        Click(window, "Theme");
        Check(!window.IsDark, "light theme restored");
        var sample = Path.GetFullPath(Path.Combine(output, "..", "samples", "시작하기.md"));
        Check(await window.OpenFileAsync(sample), "distributed sample opens");
        window.SearchBar.Visibility = Visibility.Collapsed;
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Screenshot(window, "viewer-light.png");
        Click(window, "Theme");
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Screenshot(window, "viewer-dark.png");
        var finalHash = SHA256.HashData(await File.ReadAllBytesAsync(first));
        Check(original.SequenceEqual(finalHash), "source file unchanged after open, search and theme changes");
        window.Close();
        Console.WriteLine($"{results.Count} checks passed.");
    }
}
