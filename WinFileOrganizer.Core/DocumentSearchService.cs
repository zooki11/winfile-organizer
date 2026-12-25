using System.IO.Compression;
using System.Text;
using System.Xml;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace WinFileOrganizer.Core;

public sealed class DocumentSearchService
{
    public static IReadOnlyList<string> SupportedExtensions { get; } =
        Array.AsReadOnly(new[] { ".txt", ".md", ".csv", ".json", ".docx", ".pdf" });
    private const int MaxCharacters = 2_000_000;
    private const int CacheCharacters = 8_000_000;
    private readonly object _sync = new();
    private readonly Dictionary<string, LinkedListNode<CacheItem>> _cache =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly LinkedList<CacheItem> _recent = new();
    private int _characters;

    private sealed record CacheItem(string Path, long Length, DateTime WriteUtc, string Text);
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public Task<IReadOnlyList<SearchHit>> SearchAsync(string rootDirectory, string query,
        IEnumerable<string>? extensions = null, CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<SearchHit>>(() =>
        {
            var term = Normalize(query);
            if (term.Length == 0 || !Directory.Exists(rootDirectory)) return [];
            var filters = extensions?.Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => "." + s.Trim().TrimStart('.')).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var results = new List<SearchHit>();
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true, IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline, MaxRecursionDepth = 40
            };
            foreach (var path in Directory.EnumerateFiles(Path.GetFullPath(rootDirectory), "*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var extension = Path.GetExtension(path).ToLowerInvariant();
                if (!SupportedExtensions.Contains(extension) || filters is { Count: > 0 } && !filters.Contains(extension)) continue;
                var text = Extract(path, cancellationToken);
                if (text is null) continue;
                var position = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
                if (position < 0) continue;
                var start = Math.Max(0, position - 56);
                var end = Math.Min(text.Length, position + term.Length + 84);
                results.Add(new(path, extension, (start > 0 ? "…" : "") + text[start..end] + (end < text.Length ? "…" : "")));
                if (results.Count == 250) break;
            }
            return results;
        }, cancellationToken);

    public Task<string?> ExtractTextAsync(string path, CancellationToken cancellationToken = default) =>
        Task.Run(() => Extract(path, cancellationToken), cancellationToken);

    private string? Extract(string path, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var info = new FileInfo(path);
            var ext = info.Extension.ToLowerInvariant();
            if (!info.Exists || !SupportedExtensions.Contains(ext) ||
                (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0 ||
                info.Length > (ext is ".pdf" or ".docx" ? 64L * 1024 * 1024 : 8L * 1024 * 1024)) return null;

            var length = info.Length;
            var write = info.LastWriteTimeUtc;
            lock (_sync)
            {
                if (_cache.TryGetValue(info.FullName, out var item))
                {
                    if (item.Value.Length == length && item.Value.WriteUtc == write)
                    {
                        _recent.Remove(item);
                        _recent.AddFirst(item);
                        return item.Value.Text;
                    }
                    Remove(item);
                }
            }

            using var input = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var raw = ext switch
            {
                ".docx" => ReadDocx(input, token),
                ".pdf" => ReadPdf(input, token),
                _ => ReadPlain(input),
            };
            token.ThrowIfCancellationRequested();
            var text = Normalize(raw);
            info.Refresh();
            if (!info.Exists || info.Length != length || info.LastWriteTimeUtc != write) return null;
            lock (_sync)
            {
                if (_cache.TryGetValue(info.FullName, out var old)) Remove(old);
                _cache[info.FullName] = _recent.AddFirst(new CacheItem(info.FullName, length, write, text));
                _characters += text.Length;
                while (_characters > CacheCharacters || _cache.Count > 384) Remove(_recent.Last!);
            }
            return text;
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException and not AccessViolationException)
        {
            // A malformed, removed, locked or encrypted document must not stop other matches.
            return null;
        }
    }

    private void Remove(LinkedListNode<CacheItem> item)
    {
        _characters -= item.Value.Text.Length;
        _cache.Remove(item.Value.Path);
        _recent.Remove(item);
    }

    private static string ReadPlain(Stream input)
    {
        using var buffer = new MemoryStream();
        input.CopyTo(buffer);
        ReadOnlySpan<byte> bytes = buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length));
        if (bytes.StartsWith(Encoding.UTF32.GetPreamble())) return Encoding.UTF32.GetString(bytes[4..]);
        if (bytes.StartsWith(new byte[] { 0x00, 0x00, 0xfe, 0xff })) return new UTF32Encoding(true, true).GetString(bytes[4..]);
        if (bytes.StartsWith(Encoding.Unicode.GetPreamble())) return Encoding.Unicode.GetString(bytes[2..]);
        if (bytes.StartsWith(Encoding.BigEndianUnicode.GetPreamble())) return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        if (bytes.StartsWith(Encoding.UTF8.GetPreamble())) bytes = bytes[3..];
        try { return StrictUtf8.GetString(bytes); }
        catch (DecoderFallbackException)
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(1251)!.GetString(bytes);
        }
    }

    private static string ReadDocx(Stream input, CancellationToken token)
    {
        using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
        var entry = archive.GetEntry("word/document.xml");
        if (entry is null || entry.Length > 12_582_912) return "";
        using var content = entry.Open();
        using var reader = XmlReader.Create(content, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 12_582_912
        });
        var text = new StringBuilder();
        while (!reader.EOF && text.Length < MaxCharacters)
        {
            token.ThrowIfCancellationRequested();
            var word = reader.NamespaceURI is "http://schemas.openxmlformats.org/wordprocessingml/2006/main" or "http://purl.oclc.org/ooxml/wordprocessingml/main";
            if (word && reader.NodeType == XmlNodeType.Element && reader.LocalName == "t")
            {
                text.Append(reader.ReadElementContentAsString());
                continue;
            }
            if (word && (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "p" ||
                reader.NodeType == XmlNodeType.Element && reader.LocalName is ("tab" or "br"))) text.Append(' ');
            if (!reader.Read()) break;
        }
        return text.ToString();
    }

    private static string ReadPdf(Stream input, CancellationToken token)
    {
        using var pdf = PdfDocument.Open(input);
        var result = new StringBuilder();
        for (var page = 1; page <= Math.Min(pdf.NumberOfPages, 500) && result.Length < MaxCharacters; page++)
        {
            token.ThrowIfCancellationRequested();
            result.AppendLine(ContentOrderTextExtractor.GetText(pdf.GetPage(page)));
        }
        return result.ToString();
    }

    private static string Normalize(string text)
    {
        var result = new StringBuilder(Math.Min(text.Length, MaxCharacters));
        bool gap = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c)) { gap = result.Length > 0; continue; }
            if (gap) { result.Append(' '); gap = false; }
            result.Append(c);
            if (result.Length >= MaxCharacters) break;
        }
        return result.ToString();
    }
}
