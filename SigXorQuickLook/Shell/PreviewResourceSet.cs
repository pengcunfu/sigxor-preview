using System.Text;
using SigXorQuickLook.Core;

namespace SigXorQuickLook.Shell;

/// <summary>一次预览内容的资源集合：原始文件、内存块（解码图片 / 幻灯片画面）、表格与压缩包列表。</summary>
internal sealed class PreviewResourceSet : IDisposable
{
    public sealed record Blob(byte[]? Bytes, string? FilePath, string Mime);

    private readonly Dictionary<string, Blob> _blobs = [];
    private int _blobId;

    public PreviewResourceSet(string filePath)
    {
        FilePath = filePath;
        Token = Guid.NewGuid().ToString("N");
    }

    public string Token { get; }

    public string FilePath { get; }

    /// <summary>是否允许网页通过 POST /text 保存文本内容。</summary>
    public bool AllowTextSave { get; set; }

    /// <summary>保存文本：参数为 (text, encodingIndex)，返回 null 表示成功，否则为错误信息。</summary>
    public Func<string, int, Task<string?>>? TextSave { get; set; }

    /// <summary>Markdown 渲染：输入源文本，返回 (html, error)。</summary>
    public Func<string, (string? Html, string? Error)>? RenderMarkdown { get; set; }

    public string? CsvRowsJson { get; set; }

    public string? ArchiveEntriesJson { get; set; }

    public string Url(string action) => $"https://{WebEnvironment.DataHost}/{Token}/{action}";

    public string AddBlob(byte[] bytes, string mime)
    {
        string id = (++_blobId).ToString();
        _blobs[id] = new Blob(bytes, null, mime);
        return BlobUrl(id);
    }

    public string AddFileBlob(string path, string mime)
    {
        string id = (++_blobId).ToString();
        _blobs[id] = new Blob(null, path, mime);
        return BlobUrl(id);
    }

    public Blob? FindBlob(string id) => _blobs.TryGetValue(id, out Blob? blob) ? blob : null;

    private string BlobUrl(string id) => $"https://{WebEnvironment.DataHost}/{Token}/blob/{id}";

    public void Dispose() => _blobs.Clear();
}

/// <summary>当前预览资源集（同一时刻只展示一份预览内容）。</summary>
internal sealed class PreviewResourceStore
{
    private readonly object _gate = new();
    private PreviewResourceSet? _current;

    public void Set(PreviewResourceSet set)
    {
        lock (_gate)
        {
            _current?.Dispose();
            _current = set;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _current?.Dispose();
            _current = null;
        }
    }

    public PreviewResourceSet? Find(string token)
    {
        lock (_gate)
        {
            return _current is not null && string.Equals(_current.Token, token, StringComparison.Ordinal)
                ? _current
                : null;
        }
    }

    public PreviewResourceSet? Current
    {
        get { lock (_gate) return _current; }
    }
}

/// <summary>读取共享只读文件字节（允许被其他进程占用）。</summary>
internal static class SharedFile
{
    public static byte[] ReadAllBytes(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long length = fs.Length;
        if (length > int.MaxValue) throw new IOException("文件过大，无法一次性读入内存。");
        var bytes = new byte[length];
        int offset = 0;
        while (offset < bytes.Length)
        {
            int read = fs.Read(bytes, offset, bytes.Length - offset);
            if (read == 0) break;
            offset += read;
        }
        return offset == bytes.Length ? bytes : bytes[..offset];
    }

    public static (string Text, Encoding Encoding) ReadText(string path)
    {
        byte[] bytes = ReadAllBytes(path);
        Encoding encoding = EncodingService.Detect(bytes);
        return (encoding.GetString(bytes), encoding);
    }
}
