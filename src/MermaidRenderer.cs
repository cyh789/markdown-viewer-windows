using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace MarkdownViewer;

internal sealed class MermaidRenderer
{
    // No permanent browser, no unbounded image cache, at most one render per viewer.
    private readonly SemaphoreSlim gate = new(1, 1);
    private const int MaxSourceLength = 50_000;
    private const int MaxPngBytes = 16 * 1024 * 1024;
    private static string RuntimePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MarkdownViewer", "mermaid");
    private static string ReadWorker()
    {
        using var stream = typeof(MermaidRenderer).Assembly.GetManifestResourceStream("MarkdownViewer.mermaid-worker.cjs")
            ?? throw new InvalidOperationException("내장 Mermaid 렌더러를 찾을 수 없습니다.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public async Task<BitmapSource> RenderAsync(string source, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(source)) throw new InvalidDataException("다이어그램이 비어 있습니다.");
        if (source.Length > MaxSourceLength) throw new InvalidDataException("Mermaid 원문이 50,000자를 초과합니다.");
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            var node = FindNode() ?? throw new InvalidOperationException("Node.js가 필요합니다.");
            var modules = RuntimePath;
            if (!File.Exists(Path.Combine(modules, "node_modules", "mermaid", "package.json")) ||
                !File.Exists(Path.Combine(modules, "node_modules", "puppeteer", "package.json")))
                throw new InvalidOperationException("Mermaid 초기 설정(Install-Mermaid.cmd)을 먼저 실행해 주세요.");
            var bytes = await RenderPngAsync(node, modules, source, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            using var stream = new MemoryStream(bytes, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze(); // Background creation, UI-safe and no retained stream.
            return bitmap;
        }
        finally { gate.Release(); }
    }

    private static async Task<byte[]> RenderPngAsync(string node, string modules, string source, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        var ct = timeout.Token;
        var profile = Path.Combine(Path.GetTempPath(), "MarkdownViewer-Mermaid-" + Guid.NewGuid().ToString("N"));
        using var job = new KillOnCloseJob();
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(node)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = modules
            }
        };
        // Embed the small worker to support the existing single-EXE publish flow.
        // Diagram text is sent over stdin, never on the command line.
        process.StartInfo.ArgumentList.Add("-e");
        process.StartInfo.ArgumentList.Add(ReadWorker());
        process.StartInfo.ArgumentList.Add("--");
        process.StartInfo.ArgumentList.Add(modules);
        process.StartInfo.ArgumentList.Add(profile);
        // Avoid inheriting runtime preload hooks that could run before job assignment.
        process.StartInfo.Environment.Remove("NODE_OPTIONS");
        process.StartInfo.Environment.Remove("NODE_PATH");
        process.StartInfo.Environment["PUPPETEER_CACHE_DIR"] = Path.Combine(modules, "chrome-cache");
        bool started = false, assigned = false;
        try
        {
            ct.ThrowIfCancellationRequested();
            if (!process.Start()) throw new InvalidOperationException("Mermaid 프로세스를 시작할 수 없습니다.");
            started = true;
            // The worker waits for stdin before loading Puppeteer or launching Chromium.
            job.Assign(process);
            assigned = true;
            using var registration = ct.Register(job.Dispose);
            ct.ThrowIfCancellationRequested();
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            try
            {
                await process.StandardInput.WriteAsync(JsonSerializer.Serialize(source).AsMemory(), ct).ConfigureAwait(false);
                process.StandardInput.Close();
                // Closing the job on cancel/timeout terminates the entire process tree.
                await Task.WhenAll(stdout, stderr, process.WaitForExitAsync(ct)).ConfigureAwait(false);
            }
            catch
            {
                job.Dispose();
                // Observe both reader tasks even when cancellation races a pipe failure.
                try { await Task.WhenAll(stdout, stderr).ConfigureAwait(false); } catch { }
                throw;
            }
            ct.ThrowIfCancellationRequested();
            var report = stderr.Result.Trim();
            if (process.ExitCode != 0) throw new InvalidDataException(string.IsNullOrEmpty(report) ? "Mermaid 구문 또는 렌더러 오류입니다." : report[..Math.Min(400, report.Length)]);
            var encoded = stdout.Result.Trim();
            if (encoded.Length == 0 || encoded.Length > (MaxPngBytes + 2) / 3 * 4)
                throw new InvalidDataException("Mermaid 이미지가 비어 있거나 너무 큽니다.");
            var bytes = Convert.FromBase64String(encoded);
            if (bytes.Length > MaxPngBytes || !bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
                throw new InvalidDataException("올바른 PNG 결과가 아닙니다.");
            return bytes;
        }
        catch (Exception) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        catch (Exception) when (timeout.IsCancellationRequested) { throw new TimeoutException("Mermaid 렌더링 제한 시간(45초)을 초과했습니다."); }
        finally
        {
            job.Dispose(); // kill any surviving child even after normal worker exit
            if (started)
            {
                // Assignment failure is fail-closed: the waiting worker never receives input.
                try
                {
                    if (!assigned && !process.HasExited) process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or TimeoutException or NotSupportedException) { }
            }
            // No Markdown or PNG temp files. Chromium may create this disposable profile.
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try { if (Directory.Exists(profile)) Directory.Delete(profile, recursive: true); break; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                if (attempt < 2) await Task.Delay(100).ConfigureAwait(false);
            }
        }
    }

    private static string? FindNode()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var standard = Path.Combine(programFiles, "nodejs", "node.exe");
        if (File.Exists(standard)) return standard;
        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var expanded = Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"'));
                if (!Path.IsPathFullyQualified(expanded) || expanded.StartsWith("\\\\")) continue;
                var path = Path.Combine(expanded, "node.exe");
                if (File.Exists(path)) return path;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { }
        }
        return null;
    }
}
