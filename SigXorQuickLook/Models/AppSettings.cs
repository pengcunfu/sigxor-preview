namespace SigXorQuickLook.Models;

/// <summary>快速预览设置（沿用 DevEnv / SigXor 的字段命名，便于导入旧设置）。</summary>
public sealed class PreviewSettings
{
    /// <summary>资源管理器里打开快速预览的按键（单键）。</summary>
    public string OpenShortcut { get; set; } = "Space";

    /// <summary>关闭预览浮窗的按键（单键）。</summary>
    public string CloseShortcut { get; set; } = "Esc";
}

/// <summary>应用设置（持久化到 文档\FNSoftware\SigXorQuickLook\settings.json）。</summary>
public sealed class AppSettings
{
    public string TextFontFamily { get; set; } = "Consolas";
    public double TextFontSize { get; set; } = 13;
    public double HexFontSize { get; set; } = 14;
    public int BytesPerRow { get; set; } = 16;
    public bool BackupEnabled { get; set; } = true;
    public bool WordWrap { get; set; } = true;
    public bool AutoStartWithWindows { get; set; }
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public bool ShowNotifications { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;
    public bool DarkMode { get; set; }

    public PreviewSettings Preview { get; set; } = new();
}
