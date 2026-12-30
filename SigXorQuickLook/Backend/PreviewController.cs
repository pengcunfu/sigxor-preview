using System.Diagnostics;
using System.Text.Json;
using System.Windows.Forms;
using SigXorQuickLook.Core;
using SigXorQuickLook.Core.Csv;
using SigXorQuickLook.Core.Markdown;
using SigXorQuickLook.Core.Office;
using SigXorQuickLook.Infrastructure;
using SigXorQuickLook.Models;
using SigXorQuickLook.Services;
using SigXorQuickLook.Shell;

namespace SigXorQuickLook.Backend;

/// <summary>
/// 预览浮窗的后端控制器：持有浏览历史、当前文件与内容载荷，
/// 负责把各类文件解析成网页可直接渲染的 JSON（kind + data），并处理网页发回的交互指令。
/// 相当于原来 ShellPreviewViewModel + PreviewViewModel + 各内容 ViewModel 的合并。
/// </summary>
public sealed class PreviewController : IDisposable
{
    private const long MaxTextPreviewBytes = 100L * 1024 * 1024;

    private static readonly HashSet<string> WebRenderableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".docx", ".docm", ".xlsx", ".xlsm", ".xls", ".pptx", ".pptm",
    };

    private static readonly HashSet<string> PresentationExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ppt", ".pptx", ".pptm", ".pps", ".ppsx", ".ppsm",
    };

    private static readonly HashSet<string> BrowserNativeImages = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".ico",
    };

    public const long MaxWebPptxBytes = 8L * 1024 * 1024;

    private readonly SettingsService _settings;
    private readonly BackupService _backup;
    private readonly PreviewHistory _history = new();
    private readonly PreviewResourceStore _resources = new();

    private PreviewWindowForm? _window;
    private FileEntry? _currentFile;
    private string _subtitle = "";
    private object? _content;
    private object? _state;
    private int _generation;
    private int _loadKey;
    private PreviewResourceSet? _currentSet;
    private HexDocument? _hexDoc;
    private FolderSession? _folder;
    private CancellationTokenSource? _officeCts;
    private CancellationTokenSource? _videoCts;
    private string? _slideCacheDir;
    private bool _disposed;

    public PreviewController(SettingsService settings, BackupService backup)
    {
        _settings = settings;
        _backup = backup;
    }

    internal PreviewResourceStore Resources => _resources;

    public bool CanGoPrevious => _history.CanGoPrevious;

    public bool CanGoNext => _history.CanGoNext;

    public FileEntry? CurrentFile => _currentFile;

    /// <summary>网页每次完成内容渲染后触发（key, view），供自检探针使用。</summary>
    public event Action<string, string>? Rendered;

    /// <summary>网页渲染内容失败时触发（key, error），供自检探针使用。</summary>
    public event Action<string, string>? RenderError;

    public void AttachWindow(PreviewWindowForm window)
    {
        _window = window;
        window.SetContentDirectory(_pendingContentDirectory);
    }

    private string? _pendingContentDirectory;

    private void SetContentDirectory(string? directory)
    {
        _pendingContentDirectory = directory;
        _window?.SetContentDirectory(directory);
    }

    public void ResetFiles(IReadOnlyList<FileEntry> files)
    {
        _history.Reset(files);
        _ = ShowCurrentAsync();
    }

    public void AppendFiles(IReadOnlyList<FileEntry> files)
    {
        _history.Append(files);
        _ = ShowCurrentAsync();
    }

    public void Previous()
    {
        if (_history.MovePrevious()) _ = ShowCurrentAsync();
    }

    public void Next()
    {
        if (_history.MoveNext()) _ = ShowCurrentAsync();
    }

    public object? BuildState() => _state;

    public object? OnUiReady()
    {
        if (_content is null && _history.Current is { } file)
        {
            _currentFile = file;
            _subtitle = file.IsDirectory
                ? $"{file.FullPath} · 文件夹"
                : $"{file.FullPath} · {file.SizeText} · {file.KindText}";
            PushState();
        }
        return _state;
    }

    private void PushState()
    {
        _state = new
        {
            title = _currentFile?.Name ?? "",
            subtitle = _subtitle,
            positionText = _history.PositionText,
            canPrevious = _history.CanGoPrevious,
            canNext = _history.CanGoNext,
            topmost = _window?.TopMost ?? true,
            mini = _window?.IsMini ?? false,
            dark = _settings.Current.DarkMode,
            content = _content,
        };

        if (_window is { IsUiReady: true })
            _window.SendEvent("preview.state", _state);
    }

    private async Task ShowCurrentAsync()
    {
        if (_disposed || _history.Current is not { } file) return;

        int generation = ++_generation;
        DisposeContent();
        _currentFile = file;
        _subtitle = file.IsDirectory
            ? $"{file.FullPath} · 文件夹"
            : $"{file.FullPath} · {file.SizeText} · {file.KindText}";

        int key = ++_loadKey;
        _content = View("loading", new { message = "正在加载…" }, key);
        PushState();

        object content;
        try
        {
            content = await BuildContentAsync(file, key, generation);
        }
        catch (Exception ex)
        {
            content = View("info", new { title = "预览失败", message = ex.Message }, key);
        }

        if (generation != _generation) return;
        _content = content;
        PushState();
    }

    private static object View(string kind, object data, int key) => new { kind, data, key };

    private async Task<object> BuildContentAsync(FileEntry file, int key, int generation)
    {
        var set = new PreviewResourceSet(file.FullPath);
        _resources.Set(set);
        _currentSet = set;
        SetContentDirectory(null);

        if (file.IsDirectory)
        {
            _folder = new FolderSession();
            object state = await _folder.InitializeAsync(file.FullPath);
            if (generation != _generation) return View("loading", new { message = "正在加载…" }, key);
            return View("folder", state, key);
        }

        if (!File.Exists(file.FullPath))
        {
            return View("info", new
            {
                title = "文件不存在",
                message = "文件可能已被移动、重命名或删除。",
            }, key);
        }

        long length = new FileInfo(file.FullPath).Length;
        ContentKind kind = FileTypeDetector.Detect(file.FullPath);
        switch (kind)
        {
            case ContentKind.Text:
            case ContentKind.Code:
                if (length > MaxTextPreviewBytes)
                    return TooLargeForText(file, length, key);
                return View("text", BuildTextData(set, file, allowEdit: true), key);

            case ContentKind.Markdown:
                if (length > MaxTextPreviewBytes)
                    return TooLargeForText(file, length, key);
                SetMarkdownRenderer(set);
                SetContentDirectory(Path.GetDirectoryName(file.FullPath));
                return View("markdown", new
                {
                    source = BuildTextData(set, file, allowEdit: true),
                    canRender = true,
                    renderUrl = set.Url("render"),
                }, key);

            case ContentKind.WebPage:
                SetContentDirectory(Path.GetDirectoryName(file.FullPath));
                bool renderable = !file.Name.Contains('#') && !file.Name.Contains('?');
                return View("web", new
                {
                    source = BuildTextData(set, file, allowEdit: false),
                    canRender = renderable,
                    renderError = renderable ? null : "文件名含 URL 保留字符（# 或 ?），网页渲染不可用。",
                    renderUrl = renderable
                        ? $"https://{WebEnvironment.ContentHost}/{Uri.EscapeDataString(file.Name)}"
                        : null,
                }, key);

            case ContentKind.Image:
                return await BuildImageAsync(set, file, key);

            case ContentKind.Svg:
                return View("svg", new { name = file.Name, src = set.Url("raw") }, key);

            case ContentKind.Archive:
                return await BuildArchiveAsync(set, file, key);

            case ContentKind.Csv:
                if (length > MaxTextPreviewBytes)
                    return TooLargeForText(file, length, key);
                return await BuildCsvAsync(set, file, key);

            case ContentKind.Font:
                return await BuildFontAsync(set, file, key);

            case ContentKind.Document:
                return BuildOffice(set, file, key);

            case ContentKind.Audio:
                return View("audio", new { name = file.Name, sizeText = file.SizeText, src = set.Url("raw") }, key);

            case ContentKind.Video:
                return View("video", new { name = file.Name, sizeText = file.SizeText, src = set.Url("raw") }, key);

            case ContentKind.Pdf:
                return View("pdf", new { name = file.Name, src = set.Url("raw") }, key);

            case ContentKind.Binary:
                return BuildHexView(file, set, key);

            default:
                return View("info", new
                {
                    title = "无法识别此文件类型",
                    message = "没有找到对应的预览方式，可以尝试用十六进制编辑器查看。",
                    actionLabel = "以十六进制打开",
                    action = "hex",
                }, key);
        }
    }

    private object TooLargeForText(FileEntry file, long length, int key) => View("info", new
    {
        title = "文件过大，文本预览已跳过",
        message = $"文件大小 {FileEntry.FormatSize(length)}，超过文本预览上限 {FileEntry.FormatSize(MaxTextPreviewBytes)}。请使用十六进制编辑器查看或编辑。",
        actionLabel = "以十六进制打开",
        action = "hex",
    }, key);

    private object BuildTextData(PreviewResourceSet set, FileEntry file, bool allowEdit)
    {
        set.AllowTextSave = allowEdit;
        if (allowEdit)
        {
            set.TextSave = async (text, encodingIndex) =>
            {
                try
                {
                    if (encodingIndex < 0 || encodingIndex >= EncodingService.Options.Length)
                        encodingIndex = 0;
                    var option = EncodingService.Options[encodingIndex];
                    byte[] bytes = EncodingService.EncodeWithBom(text, option.Encoding, option.WriteBom);
                    _backup.Backup(file.FullPath);
                    await AtomicFile.WriteAsync(file.FullPath, bytes);
                    return null;
                }
                catch (Exception ex)
                {
                    return ex.Message;
                }
            };
        }

        return new
        {
            path = file.FullPath,
            name = file.Name,
            allowEdit,
            fontFamily = _settings.Current.TextFontFamily,
            fontSize = PreviewTextZoom.Resolve(_settings.Current.TextFontSize),
            wordWrap = _settings.Current.WordWrap,
            highlight = Path.GetExtension(file.FullPath).ToLowerInvariant(),
            textUrl = set.Url("text"),
            saveUrl = set.Url("text"),
            encodings = EncodingService.Options.Select(option => new
            {
                name = option.Name,
                codePage = option.Encoding.CodePage,
                writeBom = option.WriteBom,
            }).ToArray(),
        };
    }

    private static void SetMarkdownRenderer(PreviewResourceSet set)
    {
        set.RenderMarkdown = text =>
        {
            try
            {
                return (MarkdownRenderer.ToHtml(text), null);
            }
            catch (Exception ex)
            {
                return (null, ex.Message);
            }
        };
    }

    private async Task<object> BuildImageAsync(PreviewResourceSet set, FileEntry file, int key)
    {
        string ext = Path.GetExtension(file.FullPath).ToLowerInvariant();
        if (BrowserNativeImages.Contains(ext))
        {
            return View("image", new
            {
                name = file.Name,
                sizeText = file.SizeText,
                src = set.Url("raw"),
            }, key);
        }

        (bool ok, byte[] png, string? error) = await Task.Run(() =>
        {
            bool success = ImageDecoder.TryDecodeToPng(file.FullPath, out byte[] data, out string? message);
            return (success, data, message);
        });

        if (ok)
        {
            return View("image", new
            {
                name = file.Name,
                sizeText = file.SizeText,
                src = set.AddBlob(png, "image/png"),
            }, key);
        }

        string messageText = ext is ".heic" or ".heif"
            ? $"{error}\n\n若仍无法打开，请到 Microsoft Store 安装「HEIF 图像扩展」与「HEVC 视频扩展」后重试。"
            : error ?? "图片加载失败";
        return View("info", new { title = "图片加载失败", message = messageText }, key);
    }

    private async Task<object> BuildCsvAsync(PreviewResourceSet set, FileEntry file, int key)
    {
        string ext = Path.GetExtension(file.FullPath).ToLowerInvariant();
        char delimiter = ext == ".tsv" ? '\t' : ',';
        CsvTableParser.Result parsed = await Task.Run(() =>
        {
            var (text, _) = SharedFile.ReadText(file.FullPath);
            return CsvTableParser.Parse(text, delimiter);
        });

        string delimiterName = parsed.Delimiter switch
        {
            '\t' => "Tab",
            ';' => "分号",
            _ => "逗号",
        };

        var notes = new List<string>();
        if (parsed.TruncatedRows) notes.Add($"行数超过 {CsvTableParser.MaxPreviewRows:N0}，已截断");
        if (parsed.TruncatedColumns) notes.Add($"列数超过 {CsvTableParser.MaxPreviewColumns}，已截断");
        string? notice = notes.Count == 0 ? null : string.Join(" · ", notes);
        string summary = $"{parsed.Rows.Count:N0} 行 × {parsed.Headers.Count:N0} 列 · 分隔符 {delimiterName}"
                         + (notice is null ? "" : $" · {notice}");

        set.CsvRowsJson = Json.Serialize(parsed.Rows);
        return View("csv", new
        {
            summary,
            notice,
            headers = parsed.Headers,
            rowsUrl = set.Url("table"),
        }, key);
    }

    private async Task<object> BuildArchiveAsync(PreviewResourceSet set, FileEntry file, int key)
    {
        ArchiveListing listing = await Task.Run(() => ArchiveListingService.List(file.FullPath));
        var rows = listing.Entries.Select(entry => new
        {
            path = entry.Path,
            isDirectory = entry.IsDirectory,
            kindText = entry.IsDirectory ? "文件夹" : "文件",
            sizeText = ArchiveListingService.FormatEntrySize(entry.Size),
            compressedText = ArchiveListingService.FormatEntrySize(entry.CompressedSize),
            modifiedText = entry.Modified?.ToString("yyyy-MM-dd HH:mm") ?? "",
        }).ToArray();

        string summary =
            $"{listing.FileCount:N0} 个文件 · {listing.DirectoryCount:N0} 个文件夹" +
            (listing.TotalUncompressed is { } total ? $" · 解压约 {FileEntry.FormatSize(total)}" : "") +
            (listing.Truncated ? " · 已截断" : "");

        set.ArchiveEntriesJson = Json.Serialize(rows);
        return View("archive", new
        {
            summary,
            notice = listing.Notice,
            error = listing.Notice is not null && listing.Entries.Count == 0 ? listing.Notice : null,
            entriesUrl = set.Url("entries"),
        }, key);
    }

    private async Task<object> BuildFontAsync(PreviewResourceSet set, FileEntry file, int key)
    {
        FontInfo info = await Task.Run(() => FontInspector.Inspect(file.FullPath, file.Name, file.Length));
        return View("font", new
        {
            summary = info.Summary,
            familyName = info.FamilyName,
            faceName = info.FaceName,
            versionText = info.VersionText,
            canPreview = info.CanPreview,
            error = info.Error,
            fontUrl = set.Url("raw"),
            format = info.Format,
        }, key);
    }

    private object BuildOffice(PreviewResourceSet set, FileEntry file, int key)
    {
        string ext = Path.GetExtension(file.FullPath).ToLowerInvariant();
        bool isWebOnly = ext is ".xls";
        bool canUseWeb = WebRenderableExtensions.Contains(ext);
        string? blockReason = null;
        if (!canUseWeb)
        {
            blockReason = null;
        }
        else if (ext is ".pptx" or ".pptm" && file.Length > MaxWebPptxBytes)
        {
            canUseWeb = false;
            blockReason =
                $"此 PPT 约 {FileEntry.FormatSize(file.Length)}，超过网页预览上限 {FileEntry.FormatSize(MaxWebPptxBytes)}。" +
                "请使用结构化预览（本机已装 PowerPoint 时会导出整页画面）。";
        }

        bool useWeb = isWebOnly || (canUseWeb && ext is ".pptx" or ".pptm");
        string webKind = ext switch
        {
            ".docx" or ".docm" => "docx",
            ".xlsx" or ".xlsm" or ".xls" => "xlsx",
            ".pptx" or ".pptm" => "pptx",
            _ => "",
        };

        return View("office", new
        {
            path = file.FullPath,
            name = file.Name,
            extension = ext,
            webKind,
            isWebOnly,
            canUseWeb,
            webBlockReason = blockReason,
            structuredAvailable = OfficeDocumentReader.CanReadStructured(ext),
            useWeb,
            rawUrl = set.Url("raw"),
        }, key);
    }

    private object BuildHexView(FileEntry file, PreviewResourceSet set, int key)
    {
        _hexDoc?.Dispose();
        _hexDoc = HexDocument.Open(file.FullPath);
        return View("hex", new
        {
            path = file.FullPath,
            name = file.Name,
            sizeText = file.SizeText,
            length = _hexDoc.Length,
            bytesPerRow = _settings.Current.BytesPerRow,
            fontSize = _settings.Current.HexFontSize,
        }, key);
    }

    // ---------- 网页交互：十六进制 ----------

    public Task<object?> HandleHexAsync(string method, JsonElement p)
    {
        HexDocument? doc = _hexDoc;
        if (doc is null)
        {
            // 内容已切换或预览已关闭时，迟到的网页请求按空结果处理，不写入崩溃日志
            return Task.FromResult<object?>(new
            {
                offset = 0,
                hex = "",
                edited = Array.Empty<int[]>(),
                length = 0,
                dirty = false,
                ok = false,
                found = false,
                cancelled = true,
            });
        }

        switch (method)
        {
            case "hex.read":
            {
                long offset = Math.Clamp(Json.GetLong(p, "offset"), 0, doc.Length);
                int count = Math.Clamp(Json.GetInt(p, "count", 4096), 0, 1024 * 1024);
                byte[] bytes = doc.ReadBytes(offset, count);
                var edited = new List<int[]>();
                if (doc.HasChanges)
                {
                    int i = 0;
                    while (i < bytes.Length)
                    {
                        if (!doc.IsEdited(offset + i)) { i++; continue; }
                        int start = i;
                        while (i < bytes.Length && doc.IsEdited(offset + i)) i++;
                        edited.Add([start, i - start]);
                    }
                }

                return Task.FromResult<object?>(new
                {
                    offset,
                    hex = Convert.ToHexString(bytes),
                    edited = edited.ToArray(),
                    length = doc.Length,
                    dirty = doc.HasChanges,
                });
            }

            case "hex.write":
            {
                long offset = Math.Clamp(Json.GetLong(p, "offset"), 0, doc.Length);
                string hex = Json.GetString(p, "hex") ?? "";
                bool insert = Json.GetBool(p, "insert");
                if (!HexFormat.TryParseHex(hex, out byte[] data))
                    throw new InvalidOperationException("十六进制格式无效。");
                if (insert)
                {
                    doc.InsertBytes(offset, data);
                }
                else
                {
                    if (offset + data.Length > doc.Length)
                        throw new InvalidOperationException("超出文件末尾，请切换到插入模式。");
                    doc.WriteBytes(offset, data);
                }
                return Task.FromResult<object?>(new { length = doc.Length, dirty = doc.HasChanges });
            }

            case "hex.delete":
            {
                long offset = Json.GetLong(p, "offset");
                long count = Json.GetLong(p, "count");
                doc.DeleteRange(offset, count);
                return Task.FromResult<object?>(new { length = doc.Length, dirty = doc.HasChanges });
            }

            case "hex.find":
            {
                string patternHex = Json.GetString(p, "pattern") ?? "";
                long from = Json.GetLong(p, "from");
                int direction = Json.GetInt(p, "direction", 1);
                if (!HexFormat.TryParseHex(patternHex, out byte[] pattern) || pattern.Length == 0)
                    return Task.FromResult<object?>(new { found = false });

                long found = -1;
                if (direction >= 0)
                {
                    long start = Math.Clamp(from, 0, doc.Length);
                    found = doc.Find(pattern, start);
                    if (found < 0 && start > 0) found = doc.Find(pattern, 0);
                }
                else
                {
                    long pos = doc.Find(pattern, 0);
                    while (pos >= 0 && pos < from)
                    {
                        found = pos;
                        pos = doc.Find(pattern, pos + 1);
                    }
                }

                return Task.FromResult<object?>(new
                {
                    found = found >= 0,
                    offset = found,
                    length = pattern.Length,
                });
            }

            case "hex.save":
            {
                try
                {
                    _backup.Backup(doc.SourcePath ?? "");
                    doc.Save(doc.SourcePath ?? throw new InvalidOperationException("没有源文件路径。"));
                    return Task.FromResult<object?>(new { ok = true, dirty = doc.HasChanges, length = doc.Length });
                }
                catch (Exception ex)
                {
                    return Task.FromResult<object?>(new { ok = false, error = ex.Message });
                }
            }

            case "hex.copy":
            {
                long offset = Json.GetLong(p, "offset");
                long count = Json.GetLong(p, "count");
                int format = Json.GetInt(p, "format");
                byte[] bytes = doc.ReadBytes(offset, (int)Math.Clamp(count, 0, int.MaxValue));
                string text = format switch
                {
                    1 => HexFormat.ToAscii(bytes),
                    2 => HexFormat.ToCArray(bytes),
                    _ => HexFormat.ToHexSpaced(bytes),
                };
                try { Clipboard.SetText(text); } catch { /* 剪贴板占用时忽略 */ }
                return Task.FromResult<object?>(new { text });
            }
        }

        return Task.FromResult<object?>(null);
    }

    // ---------- 网页交互：文件夹 ----------

    public async Task<object?> HandleFolderAsync(string method, JsonElement p)
    {
        FolderSession? folder = _folder;
        if (folder is null) return null;

        switch (method)
        {
            case "folder.navigate":
                return await folder.NavigateAsync(Json.GetString(p, "path") ?? "");
            case "folder.up":
                return await folder.UpAsync();
            case "folder.back":
                return await folder.BackAsync();
            case "folder.forward":
                return await folder.ForwardAsync();
            case "folder.refresh":
                return await folder.RefreshAsync();
            case "folder.openExplorer":
            {
                string path = Json.GetString(p, "path") ?? folder.CurrentDirectory;
                OpenInExplorer(path);
                return null;
            }
            case "folder.activate":
            {
                string path = Json.GetString(p, "path") ?? "";
                if (Directory.Exists(path))
                    return await folder.NavigateAsync(path);

                if (File.Exists(path))
                {
                    var info = new FileInfo(path);
                    var entry = new FileEntry
                    {
                        Name = info.Name,
                        FullPath = info.FullName,
                        Length = info.Length,
                        LastWriteTime = info.LastWriteTime,
                        Kind = FileTypeDetector.Detect(info.FullName),
                    };
                    _history.Append([entry]);
                    _ = ShowCurrentAsync();
                    return new { openedFile = true };
                }
                return folder.Snapshot();
            }
        }

        return null;
    }

    private static void OpenInExplorer(string path)
    {
        try
        {
            string target = Directory.Exists(path) ? path : (Path.GetDirectoryName(path) ?? "");
            if (target.Length == 0) return;
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = true });
        }
        catch
        {
            // 资源管理器不可用时忽略
        }
    }

    // ---------- 网页交互：信息卡片按钮 ----------

    public Task HandleInfoActionAsync(string action)
    {
        if (action == "hex" && _currentFile is { } file && !file.IsDirectory)
        {
            try
            {
                DisposeContent();
                var set = new PreviewResourceSet(file.FullPath);
                _resources.Set(set);
                _currentSet = set;
                _content = BuildHexView(file, set, ++_loadKey);
            }
            catch (Exception ex)
            {
                _content = View("info", new { title = "打开失败", message = ex.Message }, ++_loadKey);
            }
            PushState();
        }
        return Task.CompletedTask;
    }

    // ---------- 网页交互：视频转码兜底 ----------

    /// <summary>
    /// WebView2 无法直接解码当前视频（HEVC MOV、MKV、AVI、WMV 等）时，网页调用 video.transcode，
    /// 由内置 ffmpeg 转成 H.264 + AAC 的 MP4 后返回可播放的资源地址；转码进度经事件推送给网页。
    /// </summary>
    public async Task<object?> HandleVideoAsync(string method, JsonElement p)
    {
        if (method != "video.transcode") return null;

        FileEntry? file = _currentFile;
        PreviewResourceSet? set = _currentSet;
        if (file is null || set is null || file.IsDirectory)
            return new { ok = false, error = "当前没有可转码的视频。" };

        int generation = _generation;
        string? requestId = Json.GetString(p, "requestId");
        double duration = Json.GetDouble(p, "duration", 0);

        _videoCts?.Cancel();
        var cts = new CancellationTokenSource();
        _videoCts = cts;

        try
        {
            VideoTranscoder.Result result = await VideoTranscoder.TranscodeAsync(
                file.FullPath,
                duration > 0 ? duration : null,
                percent =>
                {
                    if (generation == _generation)
                        _window?.SendEvent("video.transcodeProgress", new { requestId, percent });
                },
                cts.Token);

            if (generation != _generation || !ReferenceEquals(_currentSet, set))
                return new { ok = false, cancelled = true };

            if (!result.Ok || result.OutputPath is null)
                return new { ok = false, error = result.Error ?? "视频转码失败。" };

            string src = set.AddFileBlob(result.OutputPath, "video/mp4");
            return new { ok = true, src };
        }
        catch (OperationCanceledException)
        {
            return new { ok = false, cancelled = true };
        }
        catch (Exception ex)
        {
            return new { ok = false, error = "视频转码失败：" + ex.Message };
        }
        finally
        {
            if (ReferenceEquals(_videoCts, cts)) _videoCts = null;
            cts.Dispose();
        }
    }

    // ---------- 网页交互：Office 结构化解析 ----------

    public async Task<object?> LoadStructuredOfficeAsync()
    {
        FileEntry? file = _currentFile;
        PreviewResourceSet? set = _currentSet;
        if (file is null || set is null) return new { ok = false, error = "没有打开的文档。" };

        _officeCts?.Cancel();
        _officeCts?.Dispose();
        var cts = new CancellationTokenSource();
        _officeCts = cts;
        CancellationToken ct = cts.Token;

        string ext = Path.GetExtension(file.FullPath).ToLowerInvariant();
        bool isPresentation = PresentationExtensions.Contains(ext);
        bool canUseWeb = WebRenderableExtensions.Contains(ext);
        string? notice = null;

        if (isPresentation && PowerPointSlideExport.IsAvailable())
        {
            try
            {
                AppPaths.EnsureCreated();
                ClearSlideCache();
                _slideCacheDir = Path.Combine(AppPaths.PreviewCacheDirectory, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_slideCacheDir);

                IReadOnlyList<string> pngPaths = await PowerPointSlideExport.ExportAsync(file.FullPath, _slideCacheDir, ct);
                ct.ThrowIfCancellationRequested();

                SlidesModel? textModel = null;
                if (OfficeDocumentReader.CanReadStructured(ext))
                {
                    try
                    {
                        textModel = await Task.Run(() => (SlidesModel)OfficeDocumentReader.Read(file.FullPath), ct);
                    }
                    catch
                    {
                        // 文字提取失败不影响画面预览
                    }
                }

                SlidesModel merged = MergeRenderedSlides(textModel, pngPaths);
                return new { ok = true, structured = SerializeModel(merged, set), notice = (string?)null };
            }
            catch (OperationCanceledException)
            {
                return new { ok = false, cancelled = true };
            }
            catch (Exception ex)
            {
                notice = $"PowerPoint 画面导出失败（{ex.Message}），将尝试文字/内嵌图预览。";
                ClearSlideCache();
            }
        }
        else if (isPresentation && !PowerPointSlideExport.IsAvailable())
        {
            notice = "未检测到 Microsoft PowerPoint。安装后可导出整页画面预览；当前仅显示文字与内嵌图片。";
        }

        if (!OfficeDocumentReader.CanReadStructured(ext))
        {
            string unsupported = notice ?? (ext is ".xls"
                ? "旧版 .xls 二进制格式由网页引擎（SheetJS）读取。"
                : $"旧版 {ext} 暂不支持结构化预览。" +
                  (isPresentation ? "请安装 Microsoft PowerPoint 以启用画面预览。" : "可用网页预览或十六进制查看。"));
            return new { ok = false, unsupported = true, notice = unsupported };
        }

        try
        {
            object model = await Task.Run(() => OfficeDocumentReader.Read(file.FullPath), ct);
            return new { ok = true, structured = SerializeModel(model, set), notice };
        }
        catch (OperationCanceledException)
        {
            return new { ok = false, cancelled = true };
        }
        catch (NotSupportedException)
        {
            return new
            {
                ok = false,
                unsupported = true,
                notice = $"此格式暂不支持结构化解析（{ext}）。",
            };
        }
        catch (Exception ex)
        {
            return new
            {
                ok = false,
                error = $"解析失败: {ex.Message}",
                notice,
                switchToWeb = canUseWeb,
            };
        }
    }

    private static SlidesModel MergeRenderedSlides(SlidesModel? textModel, IReadOnlyList<string> pngPaths)
    {
        var slides = new List<SlideData>(pngPaths.Count);
        for (int i = 0; i < pngPaths.Count; i++)
        {
            SlideData? text = textModel?.Slides.ElementAtOrDefault(i);
            slides.Add(new SlideData
            {
                Index = i + 1,
                Title = text?.Title ?? "",
                Lines = text?.Lines ?? [],
                Images = text?.Images ?? [],
                RenderedImagePath = pngPaths[i],
            });
        }

        return new SlidesModel
        {
            Slides = slides,
            SlideWidthEmu = textModel?.SlideWidthEmu ?? 0,
            SlideHeightEmu = textModel?.SlideHeightEmu ?? 0,
            ImagesTruncated = textModel?.ImagesTruncated ?? false,
        };
    }

    private static object SerializeModel(object model, PreviewResourceSet set)
    {
        switch (model)
        {
            case WordBlocksModel word:
                return new
                {
                    type = "word",
                    blocks = word.Blocks.Select(block => new
                    {
                        kind = block.Kind.ToString(),
                        text = block.Text,
                        cells = block.Cells,
                    }).ToArray(),
                    truncated = word.Truncated,
                    totalParagraphs = word.TotalParagraphs,
                };

            case SheetSetModel sheetSet:
                return new
                {
                    type = "sheet",
                    sheets = sheetSet.Sheets.Select(sheet => new
                    {
                        name = sheet.Name,
                        columns = sheet.Columns,
                        rows = sheet.Rows,
                        truncated = sheet.Truncated,
                        maxColumns = sheet.MaxColumns,
                    }).ToArray(),
                    truncated = sheetSet.Truncated,
                    totalRows = sheetSet.TotalRows,
                };

            case SlidesModel slides:
                return new
                {
                    type = "slides",
                    slides = slides.Slides.Select(slide => new
                    {
                        index = slide.Index,
                        title = slide.Title,
                        lines = slide.Lines,
                        images = slide.Images
                            .Select(image => set.AddBlob(
                                image.Bytes,
                                string.IsNullOrEmpty(image.ContentType) ? "image/png" : image.ContentType))
                            .ToArray(),
                        renderedImageUrl = slide.RenderedImagePath is not null && File.Exists(slide.RenderedImagePath)
                            ? set.AddFileBlob(slide.RenderedImagePath, "image/png")
                            : null,
                    }).ToArray(),
                    imagesTruncated = slides.ImagesTruncated,
                };

            default:
                return new { type = "unknown" };
        }
    }

    private void ClearSlideCache()
    {
        if (_slideCacheDir is null) return;
        try
        {
            if (Directory.Exists(_slideCacheDir))
                Directory.Delete(_slideCacheDir, recursive: true);
        }
        catch
        {
            // ignore
        }
        _slideCacheDir = null;
    }

    // ---------- 渲染反馈 ----------

    public void OnRendered(string key, string view) => Rendered?.Invoke(key, view);

    public void OnRenderError(string key, string error) => RenderError?.Invoke(key, error);

    // ---------- 清理 ----------

    public void DisposeContent()
    {
        _resources.Clear();
        _currentSet = null;
        _hexDoc?.Dispose();
        _hexDoc = null;
        _folder?.Dispose();
        _folder = null;
        try { _officeCts?.Cancel(); } catch { /* ignore */ }
        _officeCts?.Dispose();
        _officeCts = null;
        _videoCts?.Cancel();
        _videoCts = null;
        ClearSlideCache();
        SetContentDirectory(null);
        _content = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _generation++;
        DisposeContent();
    }
}
