using Microsoft.Web.WebView2.Core;
using SigXorQuickLook.Infrastructure;

namespace SigXorQuickLook.Shell;

/// <summary>
/// 进程内共享的 WebView2 环境与虚拟主机常量。
/// 主窗口与预览浮窗各自一个 WebView2 控件，但共用同一 UserDataFolder 与浏览器进程池。
/// </summary>
internal static class WebEnvironment
{
    /// <summary>界面 SPA 与离线库的虚拟主机（映射到 WebAssets 解压目录）。</summary>
    public const string AppHost = "app.local";

    /// <summary>文档 / 媒体字节专用域（不映射文件夹，保证 WebResourceRequested 可拦截）。</summary>
    public const string DataHost = "ql-data.local";

    /// <summary>当前预览文件所在目录的虚拟主机（Markdown 相对图片、本地网页渲染）。</summary>
    public const string ContentHost = "content.local";

    public const string AppOrigin = "https://" + AppHost;

    private static readonly string UserDataFolder = AppPaths.WebView2Directory;
    private static CoreWebView2Environment? _environment;
    private static bool? _runtimeAvailable;

    public static bool IsRuntimeAvailable()
    {
        if (_runtimeAvailable is { } cached) return cached;
        try
        {
            _runtimeAvailable = CoreWebView2Environment.GetAvailableBrowserVersionString() is not null;
        }
        catch
        {
            _runtimeAvailable = false;
        }
        return _runtimeAvailable.Value;
    }

    public static async Task<CoreWebView2Environment> GetAsync()
    {
        if (_environment is not null) return _environment;
        Directory.CreateDirectory(UserDataFolder);
        _environment = await CoreWebView2Environment.CreateAsync(null, UserDataFolder);
        return _environment;
    }

    public static CoreWebView2Environment Shared =>
        _environment ?? throw new InvalidOperationException("WebView2 环境尚未初始化");

    public static void Invalidate()
    {
        _environment = null;
        _runtimeAvailable = null;
    }

    public static async Task WarmAsync()
    {
        if (!IsRuntimeAvailable()) return;
        try { await GetAsync(); } catch { /* 预热失败不影响后续重试 */ }
    }
}
