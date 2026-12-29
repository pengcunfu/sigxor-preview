using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using SigXorQuickLook.Services;

namespace SigXorQuickLook.Shell;

/// <summary>主窗口：标准 WinForms 边框窗口，内部全部界面由 WebView2 SPA 的 main 模式绘制。</summary>
public sealed class MainWindowForm : WebShellWindow
{
    private readonly QuickLookApp _app;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool AllowClose { get; set; }

    public MainWindowForm(QuickLookApp app)
        : base("燧岚快速预览")
    {
        _app = app;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        ClientSize = new Size(600, 540);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = true;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
    }

    protected override string Mode => "main";

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!AllowClose && !_app.Exiting)
        {
            e.Cancel = true;
            _app.OnMainWindowCloseRequested();
        }
        base.OnFormClosing(e);
    }

    protected override async Task<object?> HandleMethodAsync(string method, JsonElement p)
    {
        switch (method)
        {
            case "ui.ready":
                return _app.BuildMainInit();

            case "settings.save":
                return _app.SaveSettingsFromUi(p);

            case "app.openFileDialog":
                _app.OpenFilePreviewDialog();
                return null;

            case "app.exit":
                _app.ExitApp();
                return null;

            case "app.openFolder":
                _app.OpenFolder(Json.GetString(p, "which") ?? "");
                return null;

            case "update.check":
                return await _app.CheckForUpdatesFromUiAsync();

            case "update.apply":
                return await _app.ApplyUpdateFromUiAsync();

            case "update.rollback":
                return _app.RollbackFromUi();

            default:
                return await base.HandleMethodAsync(method, p);
        }
    }

    public void SendTheme(bool dark) => SendEvent("theme.changed", new { dark });

    public void RequestCheckUpdates() => SendEvent("update.checkRequested", null);

    private object? _pendingUpdateStatus;

    public void ShowPendingUpdate(UpdateInfo info)
    {
        object payload = new
        {
            state = "available",
            version = info.Version,
            message = $"发现新版本 v{info.Version}（当前 v{VersionInfo.Version}），点击「检查更新」即可下载并升级。",
        };
        if (IsUiReady)
        {
            SendEvent("update.status", payload);
            return;
        }

        _pendingUpdateStatus = payload;
        void OnReady()
        {
            UiReady -= OnReady;
            if (_pendingUpdateStatus is not null)
            {
                SendEvent("update.status", _pendingUpdateStatus);
                _pendingUpdateStatus = null;
            }
        }
        UiReady += OnReady;
    }

    public void SendUpdateStatus(object status) => SendEvent("update.status", status);
}
