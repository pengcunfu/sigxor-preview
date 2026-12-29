using System.Diagnostics;
using System.Text.Json;
using System.Windows.Forms;
using SigXorQuickLook.Core.Toolkit;
using SigXorQuickLook.Infrastructure;
using SigXorQuickLook.Models;
using SigXorQuickLook.Services;
using SigXorQuickLook.Shell;

namespace SigXorQuickLook;

/// <summary>
/// 应用装配（WinForms ApplicationContext）：托盘、全局预览键、空格预览服务、
/// 主窗口与设置 / 更新逻辑。界面本身全部由 WebView2 内的 SPA 绘制。
/// </summary>
public sealed class QuickLookApp : ApplicationContext
{
    private readonly Control _invoker = new();
    private readonly string[] _args;
    private readonly string[] _fileArgs;
    private readonly SettingsService _settings;
    private readonly GlobalHotkeyRouter _hotkeyRouter = new();

    private TrayIconHost? _tray;
    private GlobalHotkeyService? _hotkeys;
    private System.Windows.Forms.Timer? _hotkeyWatchdog;
    private System.Windows.Forms.Timer? _updateTimer;
    private ShellPreviewService? _preview;
    private MainWindowForm? _mainWindow;
    private bool _exiting;
    private bool _trayHintShown;
    private UpdateInfo? _pendingUpdate;

    public static QuickLookApp? Current { get; private set; }

    public bool Exiting => _exiting;

    public MainWindowForm? MainWindow => _mainWindow;

    public ShellPreviewService? PreviewService => _preview;

    internal SettingsService Settings => _settings;

    public QuickLookApp(string[] args, string[] fileArgs, bool diagnostics = false)
    {
        Current = this;
        _args = args;
        _fileArgs = fileArgs;
        _ = _invoker.Handle;

        Application.ThreadException += (_, e) => CrashLog.Write(e.Exception, "UI");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            CrashLog.Write(e.ExceptionObject as Exception, "AppDomain");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashLog.Write(e.Exception, "Task");
            e.SetObserved();
        };

        AppPaths.EnsureCreated();
        _settings = new SettingsService();
        SettingsService.Normalize(_settings.Current);

        var backup = new BackupService(_settings);
        _preview = new ShellPreviewService(_settings, backup, Post, _hotkeyRouter);

        if (diagnostics)
            return;

        if (_settings.Current.AutoStartWithWindows)
        {
            try { AutostartHelper.Set(true); } catch { /* 注册表不可写时忽略 */ }
        }

        _hotkeys = new GlobalHotkeyService
        {
            KeyDown = _hotkeyRouter.HandleKeyDown,
            KeyUp = _hotkeyRouter.HandleKeyUp,
        };
        _hotkeys.Install();
        StartHotkeyWatchdog();

        // 后台预热 WebView2 环境，缩短主窗口 / 首次预览的等待
        _ = WebEnvironment.WarmAsync();

        _tray = new TrayIconHost("燧岚快速预览", AppIcon.LoadSmall());
        _tray.MainWindowRequested += () => Post(ShowMainWindow);
        _tray.OpenFileRequested += () => Post(OpenFilePreviewDialog);
        _tray.CheckUpdateRequested += () => Post(OnCheckUpdateRequested);
        _tray.ExitRequested += () => Post(ExitApp);

        SingleInstance.StartActivateListener(Post, ShowMainWindow);
        SingleInstance.StartFileListener(Post, paths => _preview?.ShowPreviewForPaths(paths));

        HandleStartupHooks();

        if (_fileArgs.Length > 0)
        {
            Post(() => _preview?.ShowPreviewForPaths(_fileArgs));
        }
        else
        {
            bool silent = _args.Any(a =>
                string.Equals(a, AutostartHelper.SilentArgument, StringComparison.OrdinalIgnoreCase));
            if (!silent)
                ShowMainWindow();
        }

        ScheduleUpdateCheck();
    }

    /// <summary>把动作投递到 UI 线程（可在任意线程调用）。</summary>
    public void Post(Action action)
    {
        if (_exiting) return;
        try
        {
            if (_invoker.InvokeRequired)
                _invoker.BeginInvoke(action);
            else
                action();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "Post");
        }
    }

    private void StartHotkeyWatchdog()
    {
        _hotkeyWatchdog = new System.Windows.Forms.Timer { Interval = 15_000 };
        _hotkeyWatchdog.Tick += (_, _) => _hotkeys?.Reinstall();
        _hotkeyWatchdog.Start();
    }

    private void HandleStartupHooks()
    {
        AppSettings settings = _settings.Current;

        if (!string.IsNullOrEmpty(StartupHooks.UpdatedTo))
        {
            WriteUpdateReadyMarker();
            if (settings.ShowNotifications)
                ShowBalloon("更新完成", $"燧岚快速预览 已更新到 v{StartupHooks.UpdatedTo}");
            return;
        }

        if (!string.IsNullOrEmpty(StartupHooks.RolledBackTo))
        {
            if (settings.ShowNotifications)
                ShowBalloon("已回滚到上一版本",
                    $"新版本 v{StartupHooks.RolledBackFrom} 启动失败，已自动回滚到 v{StartupHooks.RolledBackTo}");
            return;
        }

        if (StartupHooks.ManualRollback && settings.ShowNotifications)
            ShowBalloon("已回滚", $"已回滚到上一版本（当前 v{VersionInfo.Version}）");
    }

    private static void WriteUpdateReadyMarker()
    {
        try
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, UpdateService.UpdateReadyMarkerName), "");
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "UpdateReadyMarker");
        }
    }

    private void ScheduleUpdateCheck()
    {
        if (_settings.Current.CheckUpdatesOnStartup != true)
            return;

        _updateTimer = new System.Windows.Forms.Timer { Interval = 5000 };
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer?.Stop();
            _updateTimer?.Dispose();
            _updateTimer = null;
            if (_exiting) return;

            try
            {
                UpdateInfo? info = await new UpdateService().CheckForUpdatesAsync();
                if (info is null || _exiting) return;

                _pendingUpdate = info;
                if (_settings.Current.ShowNotifications)
                    ShowBalloon("发现新版本", $"燧岚快速预览 v{info.Version} 已发布，打开主界面「关于」页即可更新。");
                _mainWindow?.ShowPendingUpdate(info);
            }
            catch
            {
                // 启动自动检查失败时静默，不打扰用户
            }
        };
        _updateTimer.Start();
    }

    private void OnCheckUpdateRequested()
    {
        ShowMainWindow();
        if (_mainWindow is not { } window) return;
        if (window.IsUiReady)
        {
            window.RequestCheckUpdates();
        }
        else
        {
            void OnReady()
            {
                window.UiReady -= OnReady;
                window.RequestCheckUpdates();
            }
            window.UiReady += OnReady;
        }
    }

    public void ShowMainWindow()
    {
        if (_exiting) return;

        if (_mainWindow is null)
        {
            _mainWindow = new MainWindowForm(this);
            if (_pendingUpdate is not null)
            {
                UpdateInfo info = _pendingUpdate;
                _mainWindow.UiReady += () => _mainWindow?.ShowPendingUpdate(info);
            }
        }

        try
        {
            if (!_mainWindow.Visible)
                _mainWindow.Show();
            if (_mainWindow.WindowState == FormWindowState.Minimized)
                _mainWindow.WindowState = FormWindowState.Normal;
            _mainWindow.Activate();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "ShowMainWindow");
        }
    }

    public void OnMainWindowCloseRequested()
    {
        if (_exiting || _mainWindow is null) return;

        if (_settings.Current.MinimizeToTray)
        {
            _mainWindow.Hide();
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                AppSettings s = _settings.Current;
                ShowBalloon("燧岚快速预览 仍在后台运行",
                    $"在资源管理器里按 {ShortcutDefinition.FormatPreviewShortcut(s.Preview.OpenShortcut)} 即可快速预览，单击托盘图标可重新打开主界面。");
            }
            return;
        }

        ExitApp();
    }

    public void OpenFilePreviewDialog()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "选择要预览的文件",
            Multiselect = true,
            CheckFileExists = true,
        };
        if (dlg.ShowDialog() != DialogResult.OK)
            return;
        _preview?.ShowPreviewForPaths(dlg.FileNames);
    }

    public void OpenFolder(string which)
    {
        string directory = string.Equals(which, "log", StringComparison.OrdinalIgnoreCase)
            ? AppPaths.LogDirectory
            : AppPaths.DataDirectory;
        try
        {
            Directory.CreateDirectory(directory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{directory}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"无法打开目录：{ex.Message}", "燧岚快速预览", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ---------- 主窗口数据与方法 ----------

    public object BuildMainInit()
    {
        AppSettings s = _settings.Current;
        return new
        {
            version = VersionInfo.Version,
            dataDirectory = AppPaths.DataDirectory,
            logDirectory = AppPaths.LogDirectory,
            settings = BuildSettingsDto(),
            shortcutKeys = ShortcutDefinition.PreviewKeyNames
                .Select(key => new { value = key, label = FormatKeyLabel(key) })
                .ToArray(),
            shortcutHint = BuildShortcutHint(),
            dark = s.DarkMode,
            rollbackAvailable = UpdateService.HasRollbackBackup,
            pendingUpdate = _pendingUpdate is { } info
                ? new
                {
                    version = info.Version,
                    message = $"发现新版本 v{info.Version}（当前 v{VersionInfo.Version}），点击「检查更新」即可下载并升级。",
                }
                : null,
            updateStatus = new
            {
                state = "idle",
                message = "从 GitHub Releases 检查更新，下载并校验 SHA256 后自动重启完成升级。",
            },
        };
    }

    private object BuildSettingsDto()
    {
        AppSettings s = _settings.Current;
        return new
        {
            openShortcut = s.Preview.OpenShortcut,
            closeShortcut = s.Preview.CloseShortcut,
            textFontFamily = s.TextFontFamily,
            textFontSize = s.TextFontSize,
            hexFontSize = s.HexFontSize,
            bytesPerRow = s.BytesPerRow,
            backupEnabled = s.BackupEnabled,
            wordWrap = s.WordWrap,
            autoStartWithWindows = s.AutoStartWithWindows,
            showNotifications = s.ShowNotifications,
            minimizeToTray = s.MinimizeToTray,
            checkUpdatesOnStartup = s.CheckUpdatesOnStartup,
            darkMode = s.DarkMode,
        };
    }

    private string BuildShortcutHint()
    {
        string open = ShortcutDefinition.FormatPreviewShortcut(_settings.Current.Preview.OpenShortcut);
        string close = ShortcutDefinition.FormatPreviewShortcut(_settings.Current.Preview.CloseShortcut);
        return $"当前按键：在资源管理器或桌面按「{open}」打开预览，「{close}」关闭预览。";
    }

    private static string FormatKeyLabel(string key) => key switch
    {
        "Space" => "空格",
        "Enter" => "回车",
        "Tab" => "Tab",
        "Esc" => "Esc",
        "`" => "反引号",
        _ => key,
    };

    public object SaveSettingsFromUi(JsonElement p)
    {
        double textSize = Json.GetDouble(p, "textFontSize", double.NaN);
        if (double.IsNaN(textSize) || textSize < 8 || textSize > 72)
            return new { ok = false, error = "文本字号需在 8–72 之间" };

        double hexSize = Json.GetDouble(p, "hexFontSize", double.NaN);
        if (double.IsNaN(hexSize) || hexSize < 8 || hexSize > 32)
            return new { ok = false, error = "十六进制字号需在 8–32 之间" };

        int bytesPerRow = Json.GetInt(p, "bytesPerRow", -1);
        if (bytesPerRow < 8 || bytesPerRow > 32)
            return new { ok = false, error = "每行字节数需在 8–32 之间" };

        AppSettings s = _settings.Current;
        s.Preview.OpenShortcut = ShortcutDefinition.NormalizePreviewShortcut(
            Json.GetString(p, "openShortcut") ?? s.Preview.OpenShortcut, ShortcutDefinition.PreviewSpace);
        s.Preview.CloseShortcut = ShortcutDefinition.NormalizePreviewShortcut(
            Json.GetString(p, "closeShortcut") ?? s.Preview.CloseShortcut, ShortcutDefinition.PreviewEscape);
        string fontFamily = Json.GetString(p, "textFontFamily") ?? "";
        s.TextFontFamily = string.IsNullOrWhiteSpace(fontFamily) ? "Consolas" : fontFamily.Trim();
        s.TextFontSize = textSize;
        s.HexFontSize = hexSize;
        s.BytesPerRow = bytesPerRow;
        s.BackupEnabled = Json.GetBool(p, "backupEnabled");
        s.WordWrap = Json.GetBool(p, "wordWrap");
        s.AutoStartWithWindows = Json.GetBool(p, "autoStartWithWindows");
        s.ShowNotifications = Json.GetBool(p, "showNotifications");
        s.MinimizeToTray = Json.GetBool(p, "minimizeToTray");
        s.CheckUpdatesOnStartup = Json.GetBool(p, "checkUpdatesOnStartup");
        s.DarkMode = Json.GetBool(p, "darkMode");

        try
        {
            _settings.Save();
            AutostartHelper.Set(s.AutoStartWithWindows);
        }
        catch (Exception ex)
        {
            return new { ok = false, error = $"保存失败：{ex.Message}" };
        }

        ApplySettings();
        return new
        {
            ok = true,
            settings = BuildSettingsDto(),
            shortcutHint = BuildShortcutHint(),
            rollbackAvailable = UpdateService.HasRollbackBackup,
        };
    }

    /// <summary>设置保存后立即生效：主题、预览键与文本缩放。</summary>
    public void ApplySettings()
    {
        bool dark = _settings.Current.DarkMode;
        _mainWindow?.SendTheme(dark);
        _preview?.Window?.SendEvent("theme.changed", new { dark });
        PreviewTextZoom.Reset();
        _hotkeys?.Reinstall();
        _tray?.ShowBalloon("燧岚快速预览", "设置已保存并生效");
    }

    // ---------- 检查更新 / 回滚 ----------

    public async Task<object> CheckForUpdatesFromUiAsync()
    {
        try
        {
            var service = new UpdateService();
            UpdateInfo? info = await service.CheckForUpdatesAsync();
            if (info is null)
            {
                _pendingUpdate = null;
                return new { status = "up-to-date", message = $"已是最新版本（v{VersionInfo.Version}）" };
            }

            _pendingUpdate = info;
            return new
            {
                status = "available",
                version = info.Version,
                message = $"发现新版本 v{info.Version}（当前 v{VersionInfo.Version}）。",
            };
        }
        catch (Exception ex)
        {
            return new { status = "error", error = ex.Message };
        }
    }

    public async Task<object> ApplyUpdateFromUiAsync()
    {
        if (_pendingUpdate is not { } info)
            return new { ok = false, error = "没有待安装的更新，请先检查更新。" };

        var service = new UpdateService();
        try
        {
            var progress = new Progress<int>(percent =>
            {
                _mainWindow?.SendUpdateStatus(new
                {
                    state = "downloading",
                    version = info.Version,
                    progress = percent,
                    message = $"正在下载 v{info.Version}（{percent}%）...",
                });
            });

            string staged = await service.DownloadAsync(info, progress);
            _mainWindow?.SendUpdateStatus(new
            {
                state = "applying",
                version = info.Version,
                progress = 100,
                message = "下载完成，正在重启并应用更新...",
            });
            await Task.Delay(500);
            service.ApplyAndRestart(staged, info.Version, VersionInfo.Version);
            return new { ok = true };
        }
        catch (Exception ex)
        {
            return new { ok = false, error = ex.Message };
        }
    }

    public object RollbackFromUi()
    {
        if (!UpdateService.HasRollbackBackup)
            return new { ok = false, error = "没有可回滚的备份版本" };

        try
        {
            if (!new UpdateService().RollbackAndRestart())
                return new { ok = false, error = "没有可回滚的备份版本" };
            return new { ok = true };
        }
        catch (Exception ex)
        {
            return new { ok = false, error = ex.Message };
        }
    }

    private void ShowBalloon(string title, string message, ToolTipIcon icon = ToolTipIcon.Info)
    {
        if (_invoker.InvokeRequired)
            _invoker.BeginInvoke(new Action(() => _tray?.ShowBalloon(title, message, icon)));
        else
            _tray?.ShowBalloon(title, message, icon);
    }

    public static void RequestExit() => Current?.ExitApp();

    public void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;

        try { _hotkeyWatchdog?.Stop(); _hotkeyWatchdog?.Dispose(); } catch { }
        try { _updateTimer?.Stop(); _updateTimer?.Dispose(); } catch { }
        try { _preview?.Dispose(); } catch (Exception ex) { CrashLog.Write(ex, "ExitApp.Preview"); }
        try { _hotkeys?.Dispose(); } catch (Exception ex) { CrashLog.Write(ex, "ExitApp.Hotkeys"); }
        try { _tray?.Dispose(); } catch (Exception ex) { CrashLog.Write(ex, "ExitApp.Tray"); }
        SingleInstance.Dispose();

        if (_mainWindow is not null)
        {
            _mainWindow.AllowClose = true;
            try { _mainWindow.Close(); } catch { }
            _mainWindow = null;
        }

        try { _invoker.Dispose(); } catch { }
        try { ExitThread(); } catch { }
        Environment.Exit(0);
    }

    /// <summary>自检模式收尾：释放预览服务与主窗口，不触发 Environment.Exit。</summary>
    public void ShutdownForDiagnostics()
    {
        _exiting = true;
        try { _preview?.Dispose(); } catch { }
        if (_mainWindow is not null)
        {
            _mainWindow.AllowClose = true;
            try { _mainWindow.Close(); } catch { }
            _mainWindow = null;
        }
        try { _invoker.Dispose(); } catch { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_exiting)
        {
            try { _preview?.Dispose(); } catch { }
            try { _hotkeys?.Dispose(); } catch { }
            try { _tray?.Dispose(); } catch { }
            SingleInstance.Dispose();
        }
        base.Dispose(disposing);
    }
}
