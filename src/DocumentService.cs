using System.IO;
using System.Text;
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Syntax;

namespace MarkdownViewer;

internal sealed record LoadedDocument(string Path, string Text, string EncodingName, MarkdownDocument Syntax);

internal static class DocumentService
{
    internal static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables().UseTaskLists().UseEmphasisExtras(EmphasisExtraOptions.Strikethrough)
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub).UseMathematics().Build();

    public static bool IsMarkdown(string path) =>
        Path.GetExtension(path).Equals(".md", StringComparison.OrdinalIgnoreCase) ||
        Path.GetExtension(path).Equals(".markdown", StringComparison.OrdinalIgnoreCase);

    public static async Task<LoadedDocument> LoadAsync(string path, CancellationToken token = default)
    {
        path = Path.GetFullPath(path);
        if (!IsMarkdown(path)) throw new InvalidDataException(".md 또는 .markdown 파일을 선택해 주세요.");
        var bytes = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
        return await Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            var (text, encoding) = Decode(bytes);
            var syntax = Markdig.Markdown.Parse(text, Pipeline);
            token.ThrowIfCancellationRequested();
            return new LoadedDocument(path, text, encoding, syntax);
        }, token).ConfigureAwait(false);
    }

    internal static (string Text, string EncodingName) Decode(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE, 0, 0 })) return (new UTF32Encoding(false, true, true).GetString(bytes, 4, bytes.Length - 4), "UTF-32 LE");
        if (bytes.AsSpan().StartsWith(new byte[] { 0, 0, 0xFE, 0xFF })) return (new UTF32Encoding(true, true, true).GetString(bytes, 4, bytes.Length - 4), "UTF-32 BE");
        if (bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE })) return (new UnicodeEncoding(false, true, true).GetString(bytes, 2, bytes.Length - 2), "UTF-16 LE");
        if (bytes.AsSpan().StartsWith(new byte[] { 0xFE, 0xFF })) return (new UnicodeEncoding(true, true, true).GetString(bytes, 2, bytes.Length - 2), "UTF-16 BE");
        if (bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) return (new UTF8Encoding(false, true).GetString(bytes, 3, bytes.Length - 3), "UTF-8 BOM");
        try { return (new UTF8Encoding(false, true).GetString(bytes), "UTF-8"); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return (Encoding.GetEncoding(949, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(bytes), "CP949");
        }
    }
}

internal enum LinkKind { Anchor, Markdown, Web, LocalImage, Unsupported }
internal sealed record LinkTarget(LinkKind Kind, string Value, string Fragment = "");

internal static class LinkResolver
{
    public static LinkTarget Resolve(string url, string sourceFile, bool image = false)
    {
        if (string.IsNullOrWhiteSpace(url)) return new(LinkKind.Unsupported, url);
        if (url.StartsWith('#') && !image) return new(LinkKind.Anchor, Uri.UnescapeDataString(url[1..]));
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == "https" || uri.Scheme == "http"))
            return new(image ? LinkKind.Unsupported : LinkKind.Web, uri.AbsoluteUri);
        // Keep document resources local; UNC paths would perform implicit network access.
        if (url.StartsWith("\\\\") || url.StartsWith("//")) return new(LinkKind.Unsupported, url);
        if (uri is not null && uri.IsAbsoluteUri && !uri.IsFile) return new(LinkKind.Unsupported, url);
        string fragment = "";
        var hash = url.IndexOf('#');
        if (hash >= 0) { fragment = Uri.UnescapeDataString(url[(hash + 1)..]); url = url[..hash]; }
        string path;
        try
        {
            path = uri is { IsFile: true } ? uri.LocalPath : Uri.UnescapeDataString(url);
            path = Path.GetFullPath(path, Path.GetDirectoryName(sourceFile)!);
            if (path.StartsWith("\\\\")) return new(LinkKind.Unsupported, url);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or UriFormatException)
        { return new(LinkKind.Unsupported, url); }
        if (image)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return new(ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" ? LinkKind.LocalImage : LinkKind.Unsupported, path);
        }
        return new(DocumentService.IsMarkdown(path) ? LinkKind.Markdown : LinkKind.Unsupported, path, fragment);
    }
}
