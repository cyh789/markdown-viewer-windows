using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Microsoft.Win32;

namespace MarkdownViewer;

public partial class MainWindow : Window
{
    private LoadedDocument? current;
    private RenderedDocument? rendered;
    private DocumentSearch? search;
    private List<TextRange> matches = [];
    private int matchIndex = -1;
    private bool dark;
    private CancellationTokenSource? loading;
    internal string? CurrentPath => current?.Path;
    internal bool IsDark => dark;
    internal Task PendingOpen { get; private set; } = Task.CompletedTask;

    public MainWindow()
    {
        InitializeComponent();
        const string welcome = "# 편안하게 읽는 Markdown\n\n문서를 이 창으로 **끌어다 놓거나**, 위의 **파일 열기** 버튼을 눌러 시작하세요.\n\n## 필요한 것만, 가까이에\n\n- 왼쪽 목차로 원하는 부분에 바로 이동\n- **Ctrl+F**로 문서 안의 단어 검색\n- **A− / A+**로 읽기 편한 글자 크기 선택\n- 밝은 테마와 어두운 테마 전환\n\n## 내 파일은 그대로\n\n이 프로그램은 **읽기 전용**입니다. 문서를 열거나 테마를 바꿔도 원본 파일은 수정하지 않습니다.\n\n> 인터넷 연결 없이, PC에 있는 Markdown 문서를 읽을 수 있습니다.\n";
        var initial = new LoadedDocument(Path.Combine(AppContext.BaseDirectory, "welcome.md"), welcome, "UTF-8", Markdig.Markdown.Parse(welcome, DocumentService.Pipeline));
        Display(initial);
        Closed += (_, _) => { loading?.Cancel(); loading?.Dispose(); };
    }

    internal async Task<bool> OpenFileAsync(string path, string fragment = "")
    {
        loading?.Cancel();
        var cancellation = new CancellationTokenSource();
        loading = cancellation;
        ErrorBar.Visibility = Visibility.Collapsed;
        StatusText.Text = "문서를 여는 중…";
        try
        {
            var loaded = await DocumentService.LoadAsync(path, cancellation.Token);
            if (cancellation.IsCancellationRequested) return false;
            // Build the replacement first, so an unsuccessful render cannot remove the old document.
            Display(loaded);
            current = loaded;
            Title = $"{Path.GetFileName(loaded.Path)} — Markdown Viewer";
            FileTitle.Text = Path.GetFileName(loaded.Path);
            FilePathText.Text = loaded.Path;
            FilePathText.ToolTip = loaded.Path;
            RefreshButton.IsEnabled = true;
            StatusText.Text = $"{loaded.EncodingName}  ·  {loaded.Text.Length:N0}자  ·  읽기 전용";
            if (!string.IsNullOrEmpty(fragment)) JumpTo(fragment);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or FormatException or System.Runtime.InteropServices.COMException)
        {
            if (!cancellation.IsCancellationRequested)
            {
                ShowError(ex switch
                {
                    FileNotFoundException or DirectoryNotFoundException => "파일을 찾을 수 없습니다. 위치를 확인해 주세요.",
                    UnauthorizedAccessException => "이 파일을 읽을 권한이 없습니다.",
                    InvalidDataException => ex.Message,
                    System.Text.DecoderFallbackException => "파일의 문자 인코딩을 읽을 수 없습니다. UTF-8로 저장한 문서를 열어 주세요.",
                    _ => "문서를 열 수 없습니다. " + ex.Message
                });
                StatusText.Text = current is null ? "준비됨" : $"{current.EncodingName}  ·  기존 문서 유지";
            }
            return false;
        }
        finally
        {
            if (ReferenceEquals(loading, cancellation)) loading = null;
            cancellation.Dispose();
        }
    }

    private void Display(LoadedDocument loaded)
    {
        var next = new MarkdownRenderer(loaded, url => _ = NavigateAsync(url)).Render();
        var nextSearch = new DocumentSearch(next.Document);
        Reader.Document = next.Document;
        rendered = next;
        search = nextSearch;
        Outline.ItemsSource = next.Headings;
        OutlineCount.Text = $"{next.Headings.Count}개의 제목";
        FindMatches();
    }

    internal async Task NavigateAsync(string url)
    {
        if (current is null) return;
        try
        {
            var target = LinkResolver.Resolve(url, current.Path);
            switch (target.Kind)
            {
                case LinkKind.Anchor: JumpTo(target.Value); break;
                case LinkKind.Markdown: await OpenFileAsync(target.Value, target.Fragment); break;
                case LinkKind.Web: Process.Start(new ProcessStartInfo(target.Value) { UseShellExecute = true }); break;
                default: ShowError("이 링크 형식은 지원하지 않습니다. 문서 링크와 http/https 웹 링크를 열 수 있습니다."); break;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or System.ComponentModel.Win32Exception or UriFormatException)
        { ShowError("링크를 열 수 없습니다. " + ex.Message); }
    }

    private void JumpTo(string id)
    {
        var heading = rendered?.Headings.FirstOrDefault(h => h.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (heading is null) { ShowError("문서에서 해당 제목을 찾지 못했습니다."); return; }
        Outline.SelectedItem = heading;
        Dispatcher.BeginInvoke(() => heading.Target.BringIntoView());
    }
    private void ShowError(string message) { ErrorText.Text = message; ErrorBar.Visibility = Visibility.Visible; }
    private async void OnOpen(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Markdown 문서 열기", Filter = "Markdown 문서 (*.md;*.markdown)|*.md;*.markdown", CheckFileExists = true, Multiselect = false };
        if (current is not null) dialog.InitialDirectory = Path.GetDirectoryName(current.Path);
        if (dialog.ShowDialog(this) == true) await OpenFileAsync(dialog.FileName);
    }
    private async void OnRefresh(object sender, RoutedEventArgs e) { if (current is not null) await OpenFileAsync(current.Path); }
    private void OnHeadingSelected(object sender, SelectionChangedEventArgs e) { if (Outline.SelectedItem is HeadingEntry heading) heading.Target.BringIntoView(); }
    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Any(DocumentService.IsMarkdown) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    private async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var files = e.Data.GetData(DataFormats.FileDrop) as string[];
        var path = files?.FirstOrDefault(DocumentService.IsMarkdown);
        if (path is null) { ShowError(".md 또는 .markdown 파일을 끌어다 놓아 주세요."); return; }
        e.Effects = DragDropEffects.Copy;
        PendingOpen = OpenFileAsync(path);
        await PendingOpen;
    }
    private void OnTheme(object sender, RoutedEventArgs e) { dark = !dark; Theme.Apply(dark); ThemeButton.Content = dark ? "밝은 테마" : "어두운 테마"; }
    private void OnZoomOut(object sender, RoutedEventArgs e) => SetZoom(Reader.Zoom - 10);
    private void OnZoomIn(object sender, RoutedEventArgs e) => SetZoom(Reader.Zoom + 10);
    private void SetZoom(double value) { Reader.Zoom = Math.Clamp(value, 70, 180); ZoomLabel.Text = $"{Reader.Zoom:0}%"; }
    private void OnSearch(object sender, RoutedEventArgs e) { SearchBar.Visibility = Visibility.Visible; SearchBox.Focus(); SearchBox.SelectAll(); }
    private void OnCloseSearch(object sender, RoutedEventArgs e) { SearchBar.Visibility = Visibility.Collapsed; Reader.Focus(); }
    private void OnSearchChanged(object sender, TextChangedEventArgs e) => FindMatches();
    private void FindMatches()
    {
        if (SearchBox is null || SearchCount is null) return;
        matches = search?.Find(SearchBox.Text) ?? [];
        matchIndex = -1;
        SearchCount.Text = string.IsNullOrWhiteSpace(SearchBox.Text) ? "" : matches.Count == 0 ? "검색 결과 없음" : $"{matches.Count}개 일치";
    }
    private void SelectMatch(int direction)
    {
        if (matches.Count == 0) return;
        matchIndex = matchIndex < 0 ? (direction > 0 ? 0 : matches.Count - 1) : (matchIndex + direction + matches.Count) % matches.Count;
        var match = matches[matchIndex];
        Reader.Selection.Select(match.Start, match.End);
        match.Start.Paragraph?.BringIntoView();
        SearchCount.Text = $"{matchIndex + 1} / {matches.Count}";
        Reader.Focus();
    }
    private void OnFindNext(object sender, RoutedEventArgs e) => SelectMatch(1);
    private void OnFindPrevious(object sender, RoutedEventArgs e) => SelectMatch(-1);
    private void OnSearchKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { SelectMatch(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1); e.Handled = true; } }
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O) { OnOpen(this, e); e.Handled = true; }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F) { OnSearch(this, e); e.Handled = true; }
        else if (e.Key == Key.F5) { OnRefresh(this, e); e.Handled = true; }
        else if (e.Key == Key.F3) { SelectMatch(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1); e.Handled = true; }
        else if (e.Key == Key.Escape) { OnCloseSearch(this, e); ErrorBar.Visibility = Visibility.Collapsed; }
    }
}
