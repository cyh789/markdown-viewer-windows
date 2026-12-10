using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MarkdownViewer;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<DocumentTab> tabs = [];
    private readonly MermaidRenderer mermaid = new();
    private DocumentTab? active;
    private DocumentTab? loadingTab;
    private RenderedDocument? rendered;
    private List<OutlineNode> outlineNodes = [];
    private DocumentSearch? search;
    private List<int> matches = [];
    private int matchIndex = -1;
    private bool dark, closing, changingTabs, changingView, outlineVisible = true;
    private bool themeInitialized;
    private ViewerThemeMode viewerThemeMode = ViewerThemeMode.System;
    private HwndSource? themeSource;
    private HwndSourceHook? themeHook;
    // The hook follows the window lifetime; no static event or background thread.
    private const int WmSettingChange = 0x001A;
    private const int WmThemeChanged = 0x031A;
    private const int WmSysColorChange = 0x0015;
    private CancellationTokenSource? loading, diagramLoading;
    private DispatcherOperation? pendingNavigation;
    internal string? CurrentPath => active?.Path;
    internal bool IsDark => dark;
    internal int OpenTabCount => tabs.Count;
    internal Task PendingOpen { get; private set; } = Task.CompletedTask;

    public MainWindow()
    {
        InitializeComponent();
        ApplyThemeMode();
        Tabs.ItemsSource = tabs;
        ShowWelcome();
    }

    private void ShowWelcome()
    {
        const string welcome = "# 편안하게 읽는 Markdown\n\n문서를 이 창으로 **끌어다 놓거나**, 위의 **파일 열기** 버튼을 눌러 시작하세요.\n\n## 필요한 것만, 가까이에\n\n- 여러 파일을 탭으로 열고 **Ctrl+Tab**으로 전환\n- 왼쪽 목차의 제목을 접고 펼치거나 **Ctrl+B**로 목차 숨기기\n- **Ctrl+F**로 문서 안의 단어 검색\n- Mermaid 코드 블록을 다이어그램으로 표시 (로컬 렌더러 설치 시)\n\n## 내 파일은 그대로\n\n이 프로그램은 **읽기 전용**입니다. 원본 파일을 수정하지 않습니다.\n";
        var initial = new LoadedDocument(Path.Combine(AppContext.BaseDirectory, "welcome.md"), welcome, "UTF-8", Markdig.Markdown.Parse(welcome, DocumentService.Pipeline));
        Activate(null, new MarkdownRenderer(initial, _ => { }).Render());
    }

    internal Task<bool> OpenFileAsync(string path, string fragment = "") => OpenFilesAsync([path], fragment);

    internal Task<bool> OpenFilesAsync(IEnumerable<string> paths, string fragment = "")
    {
        var task = OpenBatchAsync(paths.ToArray(), fragment);
        PendingOpen = task;
        return task;
    }

    private async Task<bool> OpenBatchAsync(string[] paths, string fragment)
    {
        if (closing) return false;
        var cancellation = BeginLoad(null);
        bool success = false;
        var errors = new List<string>();
        try
        {
            foreach (var path in paths)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                try
                {
                    var fullPath = Path.GetFullPath(path);
                    var existing = tabs.FirstOrDefault(t => string.Equals(t.Path, fullPath, StringComparison.OrdinalIgnoreCase));
                    if (existing is not null)
                    {
                        Activate(existing);
                    }
                    else
                    {
                        StatusText.Text = "문서를 여는 중…";
                        var loaded = await DocumentService.LoadAsync(fullPath, cancellation.Token);
                        cancellation.Token.ThrowIfCancellationRequested();
                        if (!IsCurrentLoad(cancellation)) return false;
                        var tab = new DocumentTab(loaded);
                        // Build first: a parse/render failure must leave the current tab intact.
                        var next = Render(tab);
                        changingTabs = true;
                        try { tabs.Add(tab); }
                        finally { changingTabs = false; }
                        Activate(tab, next);
                    }
                    if (!string.IsNullOrEmpty(fragment)) JumpTo(fragment);
                    success = true;
                }
                catch (Exception ex) when (IsDocumentError(ex))
                {
                    errors.Add($"{Path.GetFileName(path)}: {DescribeError(ex)}");
                }
            }
            if (IsCurrentLoad(cancellation) && errors.Count > 0) ShowError(string.Join("\n", errors));
            return success;
        }
        catch (OperationCanceledException) { return false; }
        finally { FinishLoad(cancellation); }
    }

    private CancellationTokenSource BeginLoad(DocumentTab? tab)
    {
        loading?.Cancel();
        var cancellation = new CancellationTokenSource();
        loading = cancellation;
        loadingTab = tab;
        ErrorBar.Visibility = Visibility.Collapsed;
        return cancellation;
    }

    private bool IsCurrentLoad(CancellationTokenSource cancellation) =>
        !closing && ReferenceEquals(loading, cancellation) && !cancellation.IsCancellationRequested;

    private void FinishLoad(CancellationTokenSource cancellation)
    {
        if (ReferenceEquals(loading, cancellation))
        {
            loading = null;
            loadingTab = null;
            if (!closing) UpdateStatus();
        }
        cancellation.Dispose(); // Only the operation that owns the source disposes it.
    }

    private static bool IsDocumentError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException
            or System.Security.SecurityException or FormatException or System.Runtime.InteropServices.COMException or InvalidOperationException;

    private static string DescribeError(Exception ex) => ex switch
    {
        FileNotFoundException or DirectoryNotFoundException => "파일을 찾을 수 없습니다. 위치를 확인해 주세요.",
        UnauthorizedAccessException => "이 파일을 읽을 권한이 없습니다.",
        InvalidDataException => ex.Message,
        System.Text.DecoderFallbackException => "파일의 문자 인코딩을 읽을 수 없습니다.",
        _ => "문서를 열 수 없습니다. " + ex.Message
    };

    private RenderedDocument Render(DocumentTab tab, LoadedDocument? replacement = null) =>
        new MarkdownRenderer(replacement ?? tab.Loaded, url =>
        {
            if (!closing && ReferenceEquals(active, tab)) _ = NavigateAsync(url);
        }).Render();

    private void SaveView()
    {
        if (active is null) return;
        active.Zoom = Reader.Zoom;
        active.ScrollOffset = FindScrollViewer(Reader)?.VerticalOffset ?? active.ScrollOffset;
        active.Query = SearchBox.Text;
        active.SearchVisible = SearchBar.Visibility == Visibility.Visible;
        active.CollapsedHeadings.Clear();
        foreach (var node in OutlineNode.Flatten(outlineNodes))
            if (!node.IsExpanded && node.Children.Count > 0) active.CollapsedHeadings.Add(node.Key);
    }

    private void ReleaseView()
    {
        pendingNavigation?.Abort();
        pendingNavigation = null;
        var previous = diagramLoading;
        diagramLoading = null;
        previous?.Cancel(); // also kills the renderer job, including Chromium descendants
        matches = [];
        matchIndex = -1;
        search = null;
        Outline.ItemsSource = null;
        outlineNodes = [];
        Reader.Document = null;
        rendered = null;
    }

    private void Activate(DocumentTab? tab, RenderedDocument? prepared = null)
    {
        if (closing) return;
        if (tab is not null && ReferenceEquals(active, tab) && prepared is null)
        {
            SelectTabHeader(tab);
            return;
        }

        // Only the active tab owns a WPF FlowDocument; inactive ones keep source and view state.
        var next = prepared ?? Render(tab!);
        SaveView();
        changingView = true;
        try
        {
            ReleaseView();
            active = tab;
            SelectTabHeader(tab);
            rendered = next;
            Reader.Document = next.Document;
            outlineNodes = OutlineNode.Build(next.Headings, tab?.CollapsedHeadings);
            Outline.ItemsSource = outlineNodes;
            OutlineCount.Text = $"{next.Headings.Count}개의 제목";
            SearchBox.Text = tab?.Query ?? "";
            SearchBar.Visibility = tab?.SearchVisible == true ? Visibility.Visible : Visibility.Collapsed;
            SetZoom(tab?.Zoom ?? 100);
            Title = tab is null ? "Markdown Viewer" : $"{tab.Title} — Markdown Viewer";
            FileTitle.Text = tab?.Title ?? "시작하기";
            FilePathText.Text = tab?.Path ?? "로컬 Markdown 파일을 열어 보세요.";
            FilePathText.ToolTip = tab is null ? null : $"{tab.Path}\n클릭하면 파일 위치를 엽니다.";
            FilePathText.Cursor = tab is null ? Cursors.Arrow : Cursors.Hand;
            FilePathText.SetResourceReference(TextBlock.ForegroundProperty, tab is null ? "Muted" : "Accent");
            FileLocationButton.IsEnabled = tab is not null;
            RefreshButton.IsEnabled = tab is not null;
            ErrorBar.Visibility = Visibility.Collapsed;
            UpdateStatus();
        }
        finally { changingView = false; }

        FindMatches();
        var offset = tab?.ScrollOffset ?? 0;
        NavigateLater(() => FindScrollViewer(Reader)?.ScrollToVerticalOffset(offset));
        if (next.MermaidBlocks.Count > 0)
        {
            var cancellation = new CancellationTokenSource();
            diagramLoading = cancellation;
            _ = RenderDiagramsAsync(next, cancellation);
        }
    }

    private void SelectTabHeader(DocumentTab? tab)
    {
        changingTabs = true;
        try
        {
            Tabs.SelectedItem = tab;
            if (tab is not null) Tabs.ScrollIntoView(tab);
        }
        finally { changingTabs = false; }
    }

    private void OnTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (changingTabs || closing || Tabs.SelectedItem is not DocumentTab tab) return;
        try { Activate(tab); }
        catch (Exception ex) when (IsDocumentError(ex)) { SelectTabHeader(active); ShowError(DescribeError(ex)); }
    }

    private void OnCloseTab(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: DocumentTab tab }) CloseTab(tab);
    }

    internal void CloseTab(DocumentTab tab)
    {
        int index = tabs.IndexOf(tab);
        if (index < 0 || closing) return;
        if (ReferenceEquals(loadingTab, tab)) loading?.Cancel();
        bool wasActive = ReferenceEquals(active, tab);
        changingTabs = true;
        try { tabs.Remove(tab); }
        finally { changingTabs = false; }
        if (!wasActive) { SelectTabHeader(active); UpdateStatus(); return; }
        if (tabs.Count == 0) { ShowWelcome(); return; }
        var next = tabs[Math.Min(index, tabs.Count - 1)];
        try { Activate(next); }
        catch (Exception ex) when (IsDocumentError(ex))
        {
            ShowWelcome();
            ShowError(DescribeError(ex));
        }
    }

    internal async Task RefreshAsync()
    {
        var tab = active;
        if (closing || tab is null) return;
        var cancellation = BeginLoad(tab);
        StatusText.Text = "문서를 새로 읽는 중…";
        try
        {
            var loaded = await DocumentService.LoadAsync(tab.Path, cancellation.Token);
            if (!IsCurrentLoad(cancellation) || !tabs.Contains(tab)) return;
            if (ReferenceEquals(active, tab))
            {
                var next = Render(tab, loaded);
                tab.Loaded = loaded;
                Activate(tab, next);
            }
            else tab.Loaded = loaded;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsDocumentError(ex))
        { if (IsCurrentLoad(cancellation)) ShowError(DescribeError(ex)); }
        finally { FinishLoad(cancellation); }
    }

    private async Task RenderDiagramsAsync(RenderedDocument view, CancellationTokenSource cancellation)
    {
        try
        {
            foreach (var block in view.MermaidBlocks)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                try
                {
                    var image = await mermaid.RenderAsync(block.Source, cancellation.Token);
                    if (closing || cancellation.IsCancellationRequested || !ReferenceEquals(rendered, view)) return;
                    block.ShowImage(image);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return; }
                catch (Exception ex)
                {
                    if (closing || cancellation.IsCancellationRequested || !ReferenceEquals(rendered, view)) return;
                    block.ShowError(ex.Message);
                }
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (ReferenceEquals(diagramLoading, cancellation)) diagramLoading = null;
            cancellation.Dispose();
        }
    }

    internal async Task NavigateAsync(string url)
    {
        if (closing || active is null) return;
        try
        {
            var target = LinkResolver.Resolve(url, active.Path);
            switch (target.Kind)
            {
                case LinkKind.Anchor: JumpTo(target.Value); break;
                case LinkKind.Markdown: await OpenFileAsync(target.Value, target.Fragment); break;
                case LinkKind.Web:
                    // Release our handle; do not terminate the user's external browser.
                    using (Process.Start(new ProcessStartInfo(target.Value) { UseShellExecute = true })) { }
                    break;
                default: ShowError("이 링크 형식은 지원하지 않습니다. 문서 링크와 http/https 웹 링크를 열 수 있습니다."); break;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or System.ComponentModel.Win32Exception or UriFormatException)
        { if (!closing) ShowError("링크를 열 수 없습니다. " + ex.Message); }
    }

    private void JumpTo(string id)
    {
        var node = OutlineNode.Flatten(outlineNodes).FirstOrDefault(h => h.Heading.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (node is null) { ShowError("문서에서 해당 제목을 찾지 못했습니다."); return; }
        for (var parent = node.Parent; parent is not null; parent = parent.Parent) parent.IsExpanded = true;
        node.IsSelected = true;
        NavigateLater(() => node.Heading.Target.BringIntoView());
    }

    private void NavigateLater(Action action)
    {
        pendingNavigation?.Abort();
        var expected = rendered;
        pendingNavigation = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            pendingNavigation = null;
            if (!closing && ReferenceEquals(expected, rendered)) action();
        }));
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        if (root is ScrollViewer scroll) return scroll;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindScrollViewer(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }

    private void UpdateStatus() => StatusText.Text = active is null ? "준비됨" :
        $"{active.Loaded.EncodingName}  ·  {active.Loaded.Text.Length:N0}자  ·  읽기 전용  ·  {tabs.Count}개 탭";

    private void ShowError(string message) { ErrorText.Text = message; ErrorBar.Visibility = Visibility.Visible; }

    private void OnFilePathClick(object sender, MouseButtonEventArgs e)
    {
        if (active is null || closing) return;
        e.Handled = true;
        OpenFileLocation(active);
    }

    private void OnOpenFileLocation(object sender, RoutedEventArgs e)
    {
        // A tab's context menu must open that tab's location, not the active tab's.
        var tab = sender is MenuItem menuItem ? menuItem.Tag as DocumentTab : active;
        if (tab is null || closing || !tabs.Contains(tab)) return;
        e.Handled = true;
        OpenFileLocation(tab);
    }

    private void OpenFileLocation(DocumentTab tab)
    {
        try
        {
            var path = Path.GetFullPath(tab.Path);
            var folder = Path.GetDirectoryName(path);
            var explorerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            var info = new ProcessStartInfo(explorerPath) { UseShellExecute = false };
            if (File.Exists(path))
            {
                // Explorer's /select, syntax opens the folder and selects the file.
                // A Windows file path cannot contain a double quote.
                info.Arguments = $"/select,\"{path}\"";
            }
            else if (folder is not null && Directory.Exists(folder))
            {
                // If the open file has been renamed or deleted, open its former folder.
                info.ArgumentList.Add(folder);
            }
            else
            {
                ShowError("파일 또는 상위 폴더를 찾을 수 없습니다.");
                return;
            }
            using var explorer = Process.Start(info); // Dispose our handle; Explorer belongs to the user.
        }
        catch (Exception ex) when (IsDocumentError(ex) || ex is System.ComponentModel.Win32Exception)
        {
            ShowError("파일 위치를 열 수 없습니다. " + ex.Message);
        }
    }

    private async void OnOpen(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Markdown 문서 열기", Filter = "Markdown 문서 (*.md;*.markdown)|*.md;*.markdown", CheckFileExists = true, Multiselect = true };
        if (active is not null) dialog.InitialDirectory = Path.GetDirectoryName(active.Path);
        if (dialog.ShowDialog(this) == true) await OpenFilesAsync(dialog.FileNames);
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) { PendingOpen = RefreshAsync(); await PendingOpen; }
    private void OnHeadingSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (!changingView && e.NewValue is OutlineNode node)
            NavigateLater(() => node.Heading.Target.BringIntoView());
    }

    private void OnToggleOutline(object sender, RoutedEventArgs e)
    {
        outlineVisible = !outlineVisible;
        OutlineColumn.Width = new GridLength(outlineVisible ? 230 : 0);
        OutlinePanel.Visibility = outlineVisible ? Visibility.Visible : Visibility.Collapsed;
        OutlineToggleButton.Content = outlineVisible ? "목차 숨기기" : "목차 펼치기";
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Any(DocumentService.IsMarkdown) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    private async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var files = (e.Data.GetData(DataFormats.FileDrop) as string[])?.Where(DocumentService.IsMarkdown).ToArray() ?? [];
        if (files.Length == 0) { ShowError(".md 또는 .markdown 파일을 끌어다 놓아 주세요."); return; }
        e.Effects = DragDropEffects.Copy;
        await OpenFilesAsync(files);
    }

    private void OnTheme(object sender, RoutedEventArgs e)
    {
        if (ThemeButton.ContextMenu is not { } menu) return;
        menu.PlacementTarget = ThemeButton;
        menu.IsOpen = true;
    }

    private void OnThemeModeSelected(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } ||
            !Enum.TryParse<ViewerThemeMode>(tag, out var mode)) return;
        viewerThemeMode = mode;
        ApplyThemeMode();
        e.Handled = true;
    }

    private void ApplyThemeMode()
    {
        bool nextDark = Theme.ResolveDark(viewerThemeMode);
        if (!themeInitialized || nextDark != dark)
        {
            dark = nextDark;
            themeInitialized = true;
            Theme.Apply(dark);
        }
        ThemeButton.Content = viewerThemeMode switch
        {
            ViewerThemeMode.Light => "밝은 테마 ▾",
            ViewerThemeMode.Dark => "어두운 테마 ▾",
            _ => dark ? "시스템 테마 (어두움) ▾" : "시스템 테마 (밝음) ▾"
        };
        if (ThemeButton.ContextMenu is { } menu)
            foreach (var item in menu.Items.OfType<MenuItem>())
                item.IsChecked = string.Equals(item.Tag as string, viewerThemeMode.ToString(), StringComparison.Ordinal);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        themeSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        if (themeSource is not null)
        {
            // HwndSource stores hooks weakly; keep the delegate alive until close.
            themeHook = OnThemeMessage;
            themeSource.AddHook(themeHook);
        }
        if (viewerThemeMode == ViewerThemeMode.System) ApplyThemeMode();
    }

    private IntPtr OnThemeMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (!closing && viewerThemeMode == ViewerThemeMode.System &&
            message is WmSettingChange or WmThemeChanged or WmSysColorChange)
            ApplyThemeMode();
        return IntPtr.Zero; // Do not suppress normal WPF/Windows message processing.
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        // Fallback if a system notification was not received while the window was inactive.
        if (!closing && viewerThemeMode == ViewerThemeMode.System) ApplyThemeMode();
    }
    private void OnZoomOut(object sender, RoutedEventArgs e) => SetZoom(Reader.Zoom - 10);
    private void OnZoomIn(object sender, RoutedEventArgs e) => SetZoom(Reader.Zoom + 10);
    private void SetZoom(double value) { Reader.Zoom = Math.Clamp(value, 70, 180); ZoomLabel.Text = $"{Reader.Zoom:0}%"; }
    private void OnSearch(object sender, RoutedEventArgs e) { SearchBar.Visibility = Visibility.Visible; SearchBox.Focus(); SearchBox.SelectAll(); FindMatches(); }
    private void OnCloseSearch(object sender, RoutedEventArgs e)
    {
        SearchBar.Visibility = Visibility.Collapsed;
        matches = []; search = null; matchIndex = -1;
        Reader.Focus();
    }
    private void OnSearchChanged(object sender, TextChangedEventArgs e) { if (!changingView) FindMatches(); }
    private void FindMatches()
    {
        if (SearchBox is null || SearchCount is null || changingView || closing) return;
        matches = [];
        matchIndex = -1;
        if (string.IsNullOrWhiteSpace(SearchBox.Text) || SearchBar.Visibility != Visibility.Visible || rendered is null)
        {
            search = null;
            SearchCount.Text = "";
            return;
        }
        search ??= new DocumentSearch(rendered.Document);
        matches = search.FindOffsets(SearchBox.Text);
        SearchCount.Text = matches.Count == 0 ? "검색 결과 없음" : $"{matches.Count}개 일치";
    }

    private void SelectMatch(int direction)
    {
        if (matches.Count == 0 && !string.IsNullOrWhiteSpace(SearchBox.Text) && SearchBar.Visibility == Visibility.Collapsed)
        { SearchBar.Visibility = Visibility.Visible; FindMatches(); }
        if (matches.Count == 0) return;
        matchIndex = matchIndex < 0 ? (direction > 0 ? 0 : matches.Count - 1) : (matchIndex + direction + matches.Count) % matches.Count;
        var match = search?.RangeAt(matches[matchIndex], SearchBox.Text.Length);
        if (match is null) return;
        Reader.Selection?.Select(match.Start, match.End);
        match.Start.Paragraph?.BringIntoView();
        SearchCount.Text = $"{matchIndex + 1} / {matches.Count}";
        Reader.Focus();
    }
    private void OnFindNext(object sender, RoutedEventArgs e) => SelectMatch(1);
    private void OnFindPrevious(object sender, RoutedEventArgs e) => SelectMatch(-1);
    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    { if (e.Key == Key.Enter) { SelectMatch(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1); e.Handled = true; } }
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.Control && e.Key == Key.O) { OnOpen(this, e); e.Handled = true; }
        else if (modifiers == ModifierKeys.Control && e.Key == Key.F) { OnSearch(this, e); e.Handled = true; }
        else if (modifiers == ModifierKeys.Control && e.Key == Key.B) { OnToggleOutline(this, e); e.Handled = true; }
        else if (modifiers == ModifierKeys.Control && e.Key == Key.W && active is not null) { CloseTab(active); e.Handled = true; }
        else if (modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.Tab && tabs.Count > 0)
        {
            int direction = modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1;
            int index = active is null ? (direction > 0 ? -1 : 0) : tabs.IndexOf(active);
            Tabs.SelectedItem = tabs[(index + direction + tabs.Count) % tabs.Count];
            e.Handled = true;
        }
        else if (e.Key == Key.F5) { OnRefresh(this, e); e.Handled = true; }
        else if (e.Key == Key.F3) { SelectMatch(modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1); e.Handled = true; }
        else if (e.Key == Key.Escape) { OnCloseSearch(this, e); ErrorBar.Visibility = Visibility.Collapsed; }
    }

    protected override void OnClosed(EventArgs e)
    {
        closing = true;
        if (themeSource is { IsDisposed: false } && themeHook is not null)
            themeSource.RemoveHook(themeHook);
        themeHook = null;
        themeSource = null;
        changingView = true;
        loading?.Cancel();
        loading = null;
        loadingTab = null;
        ReleaseView();
        active = null;
        changingTabs = true;
        Tabs.ItemsSource = null;
        tabs.Clear();
        PendingOpen = Task.CompletedTask;
        base.OnClosed(e);
    }
}
