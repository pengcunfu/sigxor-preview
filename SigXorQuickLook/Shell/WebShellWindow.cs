using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using SigXorQuickLook.Infrastructure;
using WebView2 = Microsoft.Web.WebView2.WinForms.WebView2;

namespace SigXorQuickLook.Shell;

/// <summary>
/// 所有界面窗口的基类：一个铺满客户区的 WebView2 承载 SPA（webassets/index.html），
/// 通过 chrome.webview 消息协议与 .NET 后端双向通信。
/// 子类只负责窗口外观与业务方法分发。
/// </summary>
public abstract class WebShellWindow : Form
{
    private const int WmNcLButtonDown = 0xA1;
    private const int HtCaption = 2;

    private readonly WebView2 _view;
    private readonly Dictionary<int, TaskCompletionSource<JsonElement?>> _hostCalls = [];
    private int _hostCallId;
    private bool _initStarted;
    private bool _coreReady;
    private bool _closed;

    protected WebShellWindow(string title)
    {
        Text = title;
        Icon = AppIcon.LoadWindowIcon();
        _view = new WebView2 { Dock = DockStyle.Fill };
        Controls.Add(_view);
        Load += async (_, _) => await InitializeAsync();
        FormClosed += (_, _) => Cleanup();
    }

    /// <summary>网页路由模式：main / preview。</summary>
    protected abstract string Mode { get; }

    /// <summary>CoreWebView2 是否已初始化完成。</summary>
    protected bool IsCoreReady => _coreReady && !_closed;

    /// <summary>网页 SPA 是否已发出 ui.ready（可以接收事件推送）。</summary>
    public bool IsUiReady { get; private set; }

    /// <summary>网页 SPA 首次就绪时触发。</summary>
    public event Action? UiReady;

    protected CoreWebView2 Core =>
        _view.CoreWebView2 ?? throw new InvalidOperationException("WebView2 尚未初始化");

    private async Task InitializeAsync()
    {
        if (_initStarted) return;
        _initStarted = true;

        try
        {
            if (!WebEnvironment.IsRuntimeAvailable())
            {
                ShowFailure("未检测到 Microsoft Edge WebView2 运行时，无法显示界面。请安装 WebView2 Evergreen 运行时后重试。");
                return;
            }

            CoreWebView2Environment environment = await WebEnvironment.GetAsync();
            if (_closed) return;

            await _view.EnsureCoreWebView2Async(environment);
            if (_closed) return;

            CoreWebView2 core = _view.CoreWebView2;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = true;
            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationStarting += OnNavigationStarting;
            core.FrameNavigationStarting += OnFrameNavigationStarting;
            core.NewWindowRequested += OnNewWindowRequested;
            core.ProcessFailed += OnProcessFailed;

            core.SetVirtualHostNameToFolderMapping(
                WebEnvironment.AppHost, WebAssets.Root, CoreWebView2HostResourceAccessKind.Allow);

            _coreReady = true;
            ConfigureCore(core);
            OnCoreReady();
            core.Navigate($"https://{WebEnvironment.AppHost}/index.html?mode={Mode}");
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, GetType().Name + ".Init");
            ShowFailure($"WebView2 初始化失败：{ex.Message}");
        }
    }

    /// <summary>子类钩子：核心初始化后配置资源拦截等。</summary>
    protected virtual void ConfigureCore(CoreWebView2 core)
    {
    }

    /// <summary>子类钩子：核心就绪且即将导航时调用（可冲刷挂起的目录映射）。</summary>
    protected virtual void OnCoreReady()
    {
    }

    /// <summary>子类钩子：处理网页发来的方法调用。</summary>
    protected virtual Task<object?> HandleMethodAsync(string method, JsonElement @params)
    {
        switch (method)
        {
            case "app.openExternal":
                OpenExternal(Json.GetString(@params, "url") ?? "");
                return Task.FromResult<object?>(null);
            default:
                return Task.FromResult<object?>(null);
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(e.WebMessageAsJson);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;

            if (root.TryGetProperty("cid", out JsonElement cidElement) && cidElement.TryGetInt32(out int cid))
            {
                JsonElement? result = root.TryGetProperty("result", out JsonElement resultElement)
                    ? resultElement.Clone()
                    : null;
                if (_hostCalls.Remove(cid, out TaskCompletionSource<JsonElement?>? tcs))
                    tcs.TrySetResult(result);
                return;
            }

            if (!root.TryGetProperty("method", out JsonElement methodElement)) return;
            string method = methodElement.GetString() ?? "";
            int id = root.TryGetProperty("id", out JsonElement idElement) && idElement.TryGetInt32(out int parsedId)
                ? parsedId
                : 0;
            JsonElement @params = root.TryGetProperty("params", out JsonElement p) ? p.Clone() : default;

            _ = DispatchAsync(id, method, @params);
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, GetType().Name + ".WebMessage");
        }
    }

    private async Task DispatchAsync(int id, string method, JsonElement @params)
    {
        if (method == "ui.ready")
        {
            bool first = !IsUiReady;
            IsUiReady = true;
            if (first)
            {
                try { UiReady?.Invoke(); } catch (Exception ex) { CrashLog.Write(ex, "UiReady"); }
            }
        }

        try
        {
            object? result = await HandleMethodAsync(method, @params);
            SendRaw(Json.Serialize(new Dictionary<string, object?>
            {
                ["id"] = id,
                ["ok"] = true,
                ["result"] = result,
            }));
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, GetType().Name + ".Method:" + method);
            SendRaw(Json.Serialize(new Dictionary<string, object?>
            {
                ["id"] = id,
                ["ok"] = false,
                ["error"] = ex.Message,
            }));
        }
    }

    /// <summary>向网页推送事件（{event, data}）。</summary>
    public void SendEvent(string name, object? data)
    {
        SendRaw(Json.Serialize(new Dictionary<string, object?>
        {
            ["event"] = name,
            ["data"] = data,
        }));
    }

    private void SendRaw(string json)
    {
        if (!IsCoreReady) return;
        try { Core.PostWebMessageAsJson(json); }
        catch (Exception ex) { CrashLog.Write(ex, GetType().Name + ".PostMessage"); }
    }

    /// <summary>由 .NET 主动调用网页方法（{cid, method, params}），返回网页的 result。</summary>
    public async Task<JsonElement?> InvokeJsAsync(string method, object? @params = null, int timeoutMs = 15000)
    {
        if (!IsCoreReady)
            throw new InvalidOperationException("WebView2 尚未就绪");

        int cid = Interlocked.Increment(ref _hostCallId);
        var tcs = new TaskCompletionSource<JsonElement?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _hostCalls[cid] = tcs;

        SendRaw(Json.Serialize(new Dictionary<string, object?>
        {
            ["cid"] = cid,
            ["method"] = method,
            ["params"] = @params,
        }));

        using var cts = new CancellationTokenSource(timeoutMs);
        using CancellationTokenRegistration registration = cts.Token.Register(
            () => tcs.TrySetException(new TimeoutException($"网页调用超时：{method}")));

        try
        {
            return await tcs.Task;
        }
        finally
        {
            _hostCalls.Remove(cid);
        }
    }

    /// <summary>按调用方的物理像素坐标把窗口拖起来（无边框标题栏拖动）。</summary>
    protected void StartDrag()
    {
        try
        {
            ReleaseCapture();
            SendMessage(Handle, WmNcLButtonDown, HtCaption, 0);
        }
        catch
        {
            // 拖动失败不影响窗口
        }
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out Uri? uri)) return;
        if (uri.Scheme is "https" or "http" && uri.Host.Equals(WebEnvironment.AppHost, StringComparison.OrdinalIgnoreCase))
            return;
        if (uri.Scheme is "about" or "data" or "blob") return;

        e.Cancel = true;
        OpenExternal(e.Uri);
    }

    private void OnFrameNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out Uri? uri)) return;
        if (uri.Scheme is not ("https" or "http")) return;

        string host = uri.Host;
        if (host.Equals(WebEnvironment.AppHost, StringComparison.OrdinalIgnoreCase)
            || host.Equals(WebEnvironment.ContentHost, StringComparison.OrdinalIgnoreCase)
            || host.Equals(WebEnvironment.DataHost, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        e.Cancel = true;
        OpenExternal(e.Uri);
    }

    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (!string.IsNullOrEmpty(e.Uri)) OpenExternal(e.Uri);
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        CrashLog.Write(new InvalidOperationException($"WebView2 进程异常：{e.ProcessFailedKind}"), GetType().Name + ".ProcessFailed");
        if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited)
            WebEnvironment.Invalidate();
        if (_closed) return;

        // 渲染进程崩溃：延迟重新加载 SPA；网页会重新发送 ui.ready 并拉取最新状态
        _ = Task.Delay(600).ContinueWith(_ =>
        {
            if (_closed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (_closed || !IsCoreReady) return;
                    try { Core.Reload(); } catch { /* ignore */ }
                }));
            }
            catch
            {
                // 窗口已关闭
            }
        });
    }

    public static void OpenExternal(string url)
    {
        try
        {
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            }
        }
        catch
        {
            // 无默认浏览器等场景忽略
        }
    }

    protected void ShowFailure(string message)
    {
        try
        {
            _view.Visible = false;
            var label = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Padding = new Padding(24),
                Text = message,
                ForeColor = Color.Firebrick,
                BackColor = Color.White,
            };
            Controls.Add(label);
            label.BringToFront();
        }
        catch
        {
            // ignore
        }
    }

    private void Cleanup()
    {
        _closed = true;
        foreach (TaskCompletionSource<JsonElement?> tcs in _hostCalls.Values)
            tcs.TrySetCanceled();
        _hostCalls.Clear();
        try
        {
            if (_view.CoreWebView2 is not null)
            {
                _view.CoreWebView2.WebMessageReceived -= OnWebMessageReceived;
                _view.CoreWebView2.NavigationStarting -= OnNavigationStarting;
                _view.CoreWebView2.FrameNavigationStarting -= OnFrameNavigationStarting;
                _view.CoreWebView2.NewWindowRequested -= OnNewWindowRequested;
                _view.CoreWebView2.ProcessFailed -= OnProcessFailed;
            }
        }
        catch
        {
            // 浏览器进程已退出时忽略
        }
    }

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
}
