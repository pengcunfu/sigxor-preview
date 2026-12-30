using System.IO;

namespace SigxorPreview.Infrastructure;

/// <summary>应用数据目录：文档\FNSoftware\SigxorPreview（与 DevEnv / SigXor 同一提供商根目录）。</summary>
public static class AppPaths
{
    public const string VendorName = "FNSoftware";
    public const string ProductName = "SigxorPreview";

    private static readonly string DocumentsDirectory =
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    public static string DataDirectory { get; } = Path.Combine(DocumentsDirectory, VendorName, ProductName);
    public static string SettingsPath => Path.Combine(DataDirectory, "settings.json");
    public static string BackupDirectory => Path.Combine(DataDirectory, "Backups");
    public static string LogDirectory => Path.Combine(DataDirectory, "Logs");
    public static string PreviewCacheDirectory => Path.Combine(DataDirectory, "PreviewCache");
    public static string WebView2Directory => Path.Combine(DataDirectory, "WebView2");
    public static string WebAssetsDirectory => Path.Combine(DataDirectory, "WebAssets");
    public static string ToolsDirectory => Path.Combine(DataDirectory, "Tools");
    public static string CrashLogPath => Path.Combine(DataDirectory, "crash.log");

    /// <summary>上一次标识改名前的应用数据目录（原 SigxorQuickLook）：首次启动只读导入设置，不改动其中文件。</summary>
    public static string PreviousProductDataDirectory { get; } = Path.Combine(
        DocumentsDirectory, VendorName, "SigxorQuickLook");

    /// <summary>更早的旧标识数据目录（原 SigXorQuickLook）：首次启动只读导入设置，不改动其中文件。</summary>
    public static string LegacyProductDataDirectory { get; } = Path.Combine(
        DocumentsDirectory, VendorName, "SigXorQuickLook");

    /// <summary>DevEnv / SigXor 的预览设置与缓存目录（首次启动只读导入设置）。</summary>
    public static string LegacySigXorDataDirectory { get; } = Path.Combine(
        DocumentsDirectory, VendorName, "SigXor");

    private static readonly object Sync = new();
    private static bool _ensured;

    public static void EnsureCreated()
    {
        lock (Sync)
        {
            if (_ensured) return;
            Directory.CreateDirectory(DataDirectory);
            Directory.CreateDirectory(BackupDirectory);
            Directory.CreateDirectory(LogDirectory);
            Directory.CreateDirectory(PreviewCacheDirectory);
            Directory.CreateDirectory(WebView2Directory);
            Directory.CreateDirectory(WebAssetsDirectory);
            Directory.CreateDirectory(ToolsDirectory);
            _ensured = true;
        }
    }
}
