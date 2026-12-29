using SigXorQuickLook.Core;

namespace SigXorQuickLook.Backend;

/// <summary>文件夹预览会话：目录导航（后退 / 前进 / 上级 / 刷新）与文件列表。</summary>
internal sealed class FolderSession : IDisposable
{
    private readonly Stack<string> _back = new();
    private readonly Stack<string> _forward = new();
    private List<FileEntry> _entries = [];
    private string _status = "";
    private CancellationTokenSource? _cts;
    private bool _disposed;

    public string CurrentDirectory { get; private set; } = "";

    public Task<object> InitializeAsync(string path) => NavigateAsync(path, addHistory: false);

    public async Task<object> NavigateAsync(string path, bool addHistory = true)
    {
        if (_disposed) return Snapshot();

        if (!Directory.Exists(path))
        {
            if (FileSystemService.GetParent(path) is not { } parent)
                return Snapshot();
            path = parent;
        }

        if (addHistory
            && CurrentDirectory.Length > 0
            && !string.Equals(CurrentDirectory, path, StringComparison.OrdinalIgnoreCase))
        {
            _back.Push(CurrentDirectory);
            _forward.Clear();
        }

        _cts?.Cancel();
        _cts?.Dispose();
        var cts = new CancellationTokenSource();
        _cts = cts;

        CurrentDirectory = path;
        try
        {
            List<FileEntry> list = await Task.Run(() => FileSystemService.Enumerate(path), cts.Token);
            if (cts.IsCancellationRequested || _disposed)
                return Snapshot();

            _entries = list;
            _status = $"{list.Count} 项";
        }
        catch (OperationCanceledException)
        {
            return Snapshot();
        }
        catch (Exception ex)
        {
            _entries = [];
            _status = $"加载失败：{ex.Message}";
        }

        return Snapshot();
    }

    public async Task<object> UpAsync()
    {
        return FileSystemService.GetParent(CurrentDirectory) is { } parent
            ? await NavigateAsync(parent)
            : Snapshot();
    }

    public async Task<object> BackAsync()
    {
        if (_back.Count == 0) return Snapshot();
        _forward.Push(CurrentDirectory);
        return await NavigateAsync(_back.Pop(), addHistory: false);
    }

    public async Task<object> ForwardAsync()
    {
        if (_forward.Count == 0) return Snapshot();
        _back.Push(CurrentDirectory);
        return await NavigateAsync(_forward.Pop(), addHistory: false);
    }

    public Task<object> RefreshAsync() => NavigateAsync(CurrentDirectory, addHistory: false);

    public object Snapshot() => new
    {
        currentDirectory = CurrentDirectory,
        pathInput = CurrentDirectory,
        canGoBack = _back.Count > 0,
        canGoForward = _forward.Count > 0,
        statusText = _status,
        entries = _entries.Select(entry => new
        {
            name = entry.Name,
            fullPath = entry.FullPath,
            isDirectory = entry.IsDirectory,
            sizeText = entry.SizeText,
            kindText = entry.KindText,
            glyph = entry.Glyph,
            modifiedText = entry.LastWriteTime.ToString("yyyy-MM-dd HH:mm"),
        }).ToArray(),
    };

    public void Dispose()
    {
        _disposed = true;
        try { _cts?.Cancel(); } catch { /* 关闭预览时忽略 */ }
        _cts?.Dispose();
        _cts = null;
    }
}
