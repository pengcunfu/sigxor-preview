using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using SigxorPreview.Backend;
using SigxorPreview.Infrastructure;
using SigxorPreview.Services;

namespace SigxorPreview.Shell;

/// <summary>预览浮窗：无边框置顶窗口，标题栏与全部内容由网页绘制；支持拖动、置顶、小窗。</summary>
public sealed class PreviewWindowForm : WebShellWindow
{
    private const int MiniWidthDip = 420;
    private const int MiniHeightDip = 300;
    private const int MiniMarginDip = 12;

    private readonly PreviewController _controller;
    private readonly Action _closeRequested;
    private readonly PreviewResourceServer _resources;
    private string? _pendingContentDirectory;
    private bool _inputFocused;
    private bool _editMode;
    private bool _modalOpen;
    private bool _findOpen;
    private bool _isMini;
    private Rectangle _normalBounds;
    private bool _topmostBeforeMini;

    public PreviewWindowForm(PreviewController controller, Action closeRequested)
        : base("燧岚预览")
    {
        _controller = controller;
        _closeRequested = closeRequested;
        _resources = new PreviewResourceServer(controller.Resources);

        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(960, 680);
        controller.AttachWindow(this);
    }

    protected override string Mode => "preview";

    public bool IsMini => _isMini;

    public bool IsInEditMode() => Visible && _editMode;

    public bool IsTextInputFocused() => Visible && _inputFocused;

    /// <summary>网页内是否正显示模态确认框（此时空格 / Esc 交给网页处理）。</summary>
    public bool IsModalOpen => Visible && _modalOpen;

    /// <summary>网页内是否正显示查找条（Esc 先关闭查找条，空格交给网页）。</summary>
    public bool IsFindOpen => Visible && _findOpen;

    protected override void ConfigureCore(CoreWebView2 core)
    {
        core.WebResourceRequested += _resources.OnWebResourceRequested;
        core.AddWebResourceRequestedFilter(
            $"https://{WebEnvironment.DataHost}/*", CoreWebView2WebResourceContext.All);
    }

    protected override void OnCoreReady()
    {
        EnsureEmptyContentDirectory();
        ApplyContentDirectory(_pendingContentDirectory);
    }

    /// <summary>把当前文件所在目录映射到 content.local（Markdown 相对图片 / 本地网页 iframe）。</summary>
    public void SetContentDirectory(string? directory)
    {
        _pendingContentDirectory = directory;
        if (!IsCoreReady) return;
        ApplyContentDirectory(directory);
    }

    private void ApplyContentDirectory(string? directory)
    {
        try
        {
            string target = directory is not null && Directory.Exists(directory)
                ? directory
                : EnsureEmptyContentDirectory();
            Core.SetVirtualHostNameToFolderMapping(
                WebEnvironment.ContentHost, target, CoreWebView2HostResourceAccessKind.Allow);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "PreviewWindow.ContentDirectory");
        }
    }

    private static string EnsureEmptyContentDirectory()
    {
        string path = Path.Combine(AppPaths.PreviewCacheDirectory, "empty-content");
        Directory.CreateDirectory(path);
        return path;
    }

    protected override async Task<object?> HandleMethodAsync(string method, JsonElement p)
    {
        switch (method)
        {
            case "ui.ready":
                return _controller.OnUiReady();

            case "preview.previous":
                _controller.Previous();
                return null;

            case "preview.next":
                _controller.Next();
                return null;

            case "preview.close":
                _closeRequested();
                return null;

            case "preview.togglePin":
                TopMost = !TopMost;
                return new { topmost = TopMost };

            case "preview.toggleMini":
                if (_isMini) ExitMini();
                else EnterMini();
                return new { mini = _isMini, topmost = TopMost };

            case "window.drag":
                StartDrag();
                return null;

            case "preview.focusState":
                _inputFocused = Json.GetBool(p, "inputFocused");
                _editMode = Json.GetBool(p, "editMode");
                return null;

            case "preview.modalState":
                _modalOpen = Json.GetBool(p, "open");
                return null;

            case "preview.findState":
                _findOpen = Json.GetBool(p, "open");
                return null;

            case "text.zoom":
                PreviewTextZoom.Set(Json.GetDouble(p, "size", 13));
                return null;

            case "preview.rendered":
                _controller.OnRendered(Json.GetString(p, "key") ?? "", Json.GetString(p, "view") ?? "");
                return null;

            case "preview.renderError":
                _controller.OnRenderError(Json.GetString(p, "key") ?? "", Json.GetString(p, "error") ?? "");
                return null;

            case "info.action":
                await _controller.HandleInfoActionAsync(Json.GetString(p, "action") ?? "");
                return null;

            case "office.loadStructured":
                return await _controller.LoadStructuredOfficeAsync();

            case "video.transcode":
                return await _controller.HandleVideoAsync(method, p);

            case "hex.read":
            case "hex.write":
            case "hex.delete":
            case "hex.find":
            case "hex.save":
            case "hex.copy":
                return await _controller.HandleHexAsync(method, p);

            case "folder.navigate":
            case "folder.up":
            case "folder.back":
            case "folder.forward":
            case "folder.refresh":
            case "folder.openExplorer":
            case "folder.activate":
                return await _controller.HandleFolderAsync(method, p);

            default:
                return await base.HandleMethodAsync(method, p);
        }
    }

    private int Dpx(int dip) => (int)Math.Round(dip * DeviceDpi / 96.0);

    private void EnterMini()
    {
        if (_isMini) return;
        _normalBounds = Bounds;
        _topmostBeforeMini = TopMost;
        _isMini = true;

        Screen screen = Screen.FromPoint(Cursor.Position);
        Rectangle area = screen.WorkingArea;
        int width = Dpx(MiniWidthDip);
        int height = Dpx(MiniHeightDip);
        int margin = Dpx(MiniMarginDip);

        TopMost = true;
        Bounds = new Rectangle(area.Right - width - margin, area.Top + margin, width, height);
    }

    private void ExitMini()
    {
        if (!_isMini) return;
        _isMini = false;
        Bounds = _normalBounds;
        TopMost = _topmostBeforeMini;
    }

    public override string ToString() => "预览浮窗";
}
