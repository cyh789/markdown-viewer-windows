using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class PackagedSmoke
{
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out NativeRect rect);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowDC(IntPtr handle);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr handle, IntPtr dc);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr handle, IntPtr dc, uint flags);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);

    internal static async Task<List<string>> Run(string executable, string sample, string output)
    {
        if (!File.Exists(sample)) throw new FileNotFoundException("Smoke-test sample path is invalid.", sample);
        var results = new List<string>();
        void Pass(string name) { results.Add("PASS " + name); Console.WriteLine(results[^1]); }
        var start = new ProcessStartInfo(Path.GetFullPath(executable)) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(executable))! };
        start.ArgumentList.Add(Path.GetFullPath(sample));
        start.Environment["DOTNET_ROOT"] = Path.Combine(output, "no-runtime");
        start.Environment["DOTNET_MULTILEVEL_LOOKUP"] = "0";
        start.Environment["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = Path.Combine(output, "bundle-extraction");
        using var process = Process.Start(start)!;
        Window? dragSource = null;
        GetCursorPos(out var cursor);
        try
        {
            await Until(() => { process.Refresh(); return process.MainWindowHandle != IntPtr.Zero; });
            var handle = process.MainWindowHandle;
            var root = AutomationElement.FromHandle(handle);
            AutomationElement Find(string id) => root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id)) ?? throw new Exception("Missing control: " + id);
            async Task Click(string id) => await Task.Run(() => ((InvokePattern)Find(id).GetCurrentPattern(InvokePattern.Pattern)).Invoke());
            await Until(() => root.Current.Name.Contains(Path.GetFileName(sample)));
            Pass("self-contained EXE launches and opens command-line document with invalid DOTNET_ROOT");
            await Task.Delay(400);
            Capture(handle, Path.Combine(output, "packaged-light.png"));
            await Click("Theme");
            await Until(() => Find("Theme").Current.Name == "밝은 테마");
            Pass("packaged EXE theme button switches to dark mode");
            await Task.Delay(300);
            Capture(handle, Path.Combine(output, "packaged-dark.png"));
            await Click("Search");
            await Task.Run(() => ((ValuePattern)Find("SearchText").GetCurrentPattern(ValuePattern.Pattern)).SetValue("문서"));
            await Click("FindNext");
            await Until(() => Find("SearchCount").Current.Name.StartsWith("1 /"));
            Pass("packaged EXE search finds and selects document text");
            var targetPath = Path.GetFullPath(Path.Combine(output, "fixtures 한글", "패키지 드롭.md"));
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            await File.WriteAllTextAsync(targetPath, "# 실제 파일 드롭\n\nWindows OLE drag and drop 확인.");
            var area = root.Current.BoundingRectangle;
            SetForegroundWindow(handle);
            dragSource = new Window { Title = "파일 드롭 검증", Width = 200, Height = 90, Left = 12, Top = 80, Topmost = true, WindowStyle = WindowStyle.ToolWindow, Content = new TextBlock { Text = "Markdown 파일 드롭 검증", Margin = new Thickness(12) } };
            var dropped = new TaskCompletionSource<DragDropEffects>();
            dragSource.PreviewMouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                try { dropped.TrySetResult(DragDrop.DoDragDrop(dragSource, new DataObject(DataFormats.FileDrop, new[] { targetPath }), DragDropEffects.Copy)); }
                catch (Exception ex) { dropped.TrySetException(ex); }
            };
            dragSource.Show();
            SetForegroundWindow(new WindowInteropHelper(dragSource).Handle);
            await Task.Delay(200);
            var origin = dragSource.PointToScreen(new Point(70, 35));
            if (!SetCursorPos((int)origin.X, (int)origin.Y)) throw new Exception("Could not position cursor for native drop.");
            var motion = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(150);
                    mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
                    await Task.Delay(500);
                    SetCursorPos((int)(area.Left + area.Width * 0.65), (int)(area.Top + area.Height * 0.55));
                    await Task.Delay(1200);
                }
                finally { mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); }
            });
            var effect = await dropped.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await motion;
            dragSource.Close(); dragSource = null;
            if (effect != DragDropEffects.Copy) throw new Exception("Native drag-and-drop did not return Copy: " + effect + "; window=" + root.Current.Name + "; target=" + area);
            await Until(() => root.Current.Name.Contains("패키지 드롭.md"));
            Pass("real Windows OLE file drop opens a new document in packaged EXE");
            await File.AppendAllTextAsync(targetPath, "\n\nrefresh-probe");
            await Click("Refresh");
            await Task.Delay(400);
            await Task.Run(() => ((ValuePattern)Find("SearchText").GetCurrentPattern(ValuePattern.Pattern)).SetValue("refresh-probe"));
            await Click("FindNext");
            await Until(() => Find("SearchCount").Current.Name == "1 / 1");
            Pass("packaged EXE refresh loads external file changes");
            await Click("Theme");
            await Until(() => Find("Theme").Current.Name == "어두운 테마");
            Pass("packaged EXE returns to light theme");
        }
        finally
        {
            mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
            SetCursorPos(cursor.X, cursor.Y);
            dragSource?.Close();
            if (!process.HasExited)
            {
                process.CloseMainWindow();
                if (!await Task.Run(() => process.WaitForExit(5000))) process.Kill();
            }
        }
        return results;
    }
    private static async Task Until(Func<bool> condition)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(30))
        {
            if (await Task.Run(condition)) return;
            await Task.Delay(150);
        }
        throw new TimeoutException("Packaged UI did not reach the expected state in 30 seconds.");
    }
    private static void Capture(IntPtr handle, string path)
    {
        GetWindowRect(handle, out var rect);
        var dc = GetWindowDC(handle);
        var memory = CreateCompatibleDC(dc);
        var bitmap = CreateCompatibleBitmap(dc, rect.Right - rect.Left, rect.Bottom - rect.Top);
        var previous = SelectObject(memory, bitmap);
        try
        {
            if (!PrintWindow(handle, memory, 2)) throw new Exception("PrintWindow failed.");
            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(source));
            using var file = File.Create(path); encoder.Save(file);
        }
        finally { SelectObject(memory, previous); DeleteObject(bitmap); DeleteDC(memory); ReleaseDC(handle, dc); }
    }
}
