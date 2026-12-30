using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using SigxorPreview.Backend;
using SigxorPreview.Core;
using SigxorPreview.Core.Toolkit;
using SigxorPreview.Infrastructure;
using SigxorPreview.Models;
using SigxorPreview.Shell;

namespace SigxorPreview.Services;

/// <summary>
/// 空格预览：全局键盘钩子捕获预览键；前台为资源管理器或桌面且焦点不在输入框时，
/// 读取选中文件并弹出 Quick Look 式浮窗。也可由托盘 / 命令行直接打开文件预览。
/// </summary>
public sealed class ShellPreviewService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly BackupService _backup;
    private readonly Action<Action> _post;
    private readonly IDisposable _hotkeyRegistration;
    private readonly ExplorerSelectionService _selection = new();
    private readonly DesktopSelectionService _desktopSelection = new();
    private PreviewController? _controller;
    private PreviewWindowForm? _window;
    /// <summary>最近一次预览的资源管理器选中项，用于区分「再按空格关闭」和「换了文件继续预览」。</summary>
    private string _lastSelectionKey = "";
    private bool _disposed;

    public ShellPreviewService(
        SettingsService settings,
        BackupService backup,
        Action<Action> post,
        GlobalHotkeyRouter router)
    {
        _settings = settings;
        _backup = backup;
        _post = post;
        _hotkeyRegistration = router.Register(100, OnKeyPressed, OnKeyReleased);
    }

    public bool IsPreviewVisible =>
        _window is { Visible: true, WindowState: not FormWindowState.Minimized };

    public PreviewController? Controller => _controller;

    public PreviewWindowForm? Window => _window;

    /// <summary>
    /// 预览窗的空格 / Esc 是否仍该由我们处理：预览窗持有前台，或用户还在资源管理器里
    /// （保持「再按空格 / Esc 关闭预览」的习惯）。焦点落到其他应用后一律放行，
    /// 避免在别处打字或按 Esc 时把预览误关。
    /// </summary>
    private bool ShouldHandlePreviewCloseKey()
    {
        IntPtr foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return false;
        if (_window is { Visible: true } && foreground == _window.Handle)
            return true;

        string? className = GetWindowClassName(foreground);
        if (!InputFocusClassifier.IsExplorerClass(className)
            && !InputFocusClassifier.IsDesktopClass(className))
        {
            return false;
        }

        return !IsInputFocusOnTextBox(foreground);
    }

    private bool OnKeyPressed(int vkCode)
    {
        // 预览 / 关闭快捷键都是单键：带 Alt / Ctrl / Win 时放行给系统与 RegisterHotKey。
        // 否则低级键盘钩子会把 Alt + 空格（系统窗口菜单）、Alt + Esc（切换窗口）这类组合键吞掉。
        if (HasSystemModifier()) return false;

        // 预览窗里正显示确认框（保存 / 更新提示）时，按键交给网页模态框处理
        if (_window?.IsModalOpen == true) return false;

        // 文件夹预览的路径框、文本编辑器、查找框等输入区域需要正常输入空格，不把它当成关闭预览
        if (vkCode == VkSpace && IsPreviewVisible
            && (_window?.IsTextInputFocused() == true || _window?.IsFindOpen == true))
            return false;

        PreviewSettings preview = _settings.Current.Preview;
        int closeKey = ShortcutDefinition.ToPreviewVirtualKey(
            preview.CloseShortcut, GlobalHotkeyService.VK_ESCAPE);
        int openKey = ShortcutDefinition.ToPreviewVirtualKey(
            preview.OpenShortcut, GlobalHotkeyService.VK_SPACE);

        if (vkCode == closeKey)
        {
            if (!IsPreviewVisible || !ShouldHandlePreviewCloseKey()) return false;
            // 焦点在网页输入框或查找条打开时交给网页处理：
            // Esc 先关闭查找条，未打开查找条时再由网页关闭预览
            if (_window?.IsTextInputFocused() == true || _window?.IsFindOpen == true) return false;
            _post(ClosePreview);
            return true;
        }

        if (vkCode != openKey) return false;

        if (IsPreviewVisible)
        {
            if (_window?.IsInEditMode() == true) return false;
            if (ShouldHandlePreviewCloseKey())
            {
                IntPtr current = GetForegroundWindow();
                if (_window is { } window && current == window.Handle)
                {
                    // 预览窗自己在前台：空格就是关闭
                    _post(ClosePreview);
                    return true;
                }

                // 焦点回到资源管理器：重新读取选中项。选中项没变才关闭，
                // 换了文件则把新文件加入历史并直接预览，不需要先关窗再按一次空格。
                IntPtr captured = current;
                _post(() => ShowPreviewFromExplorer(captured, toggleIfUnchanged: true));
                return true;
            }
        }

        IntPtr foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return false;
        string? className = GetWindowClassName(foreground);

        if (InputFocusClassifier.IsExplorerClass(className)
            || InputFocusClassifier.IsDesktopClass(className))
        {
            if (IsInputFocusOnTextBox(foreground)) return false;
            IntPtr captured = foreground;
            _post(() => ShowPreviewFromExplorer(captured));
            return true;
        }

        return false;
    }

    private bool OnKeyReleased(int vkCode) => false;

    private async void ShowPreviewFromExplorer(IntPtr foreground, bool toggleIfUnchanged = false)
    {
        if (_disposed) return;

        bool onDesktop = InputFocusClassifier.IsDesktopClass(GetWindowClassName(foreground));
        IReadOnlyList<string> paths = ReadSelectedPaths(foreground, onDesktop);

        for (int attempt = 0; paths.Count == 0 && attempt < 2; attempt++)
        {
            await Task.Delay(80 * (attempt + 1));
            if (_disposed) return;
            paths = ReadSelectedPaths(foreground, onDesktop);
        }

        if (paths.Count == 0)
        {
            if (toggleIfUnchanged && IsPreviewVisible) ClosePreview();
            return;
        }

        if (toggleIfUnchanged && IsPreviewVisible && IsSelectionUnchanged(paths))
        {
            ClosePreview();
            return;
        }

        ShowPreviewForPaths(paths);
    }

    private IReadOnlyList<string> ReadSelectedPaths(IntPtr foreground, bool onDesktop)
    {
        try
        {
            return onDesktop
                ? _desktopSelection.GetSelectedFiles()
                : _selection.GetSelectedFiles(foreground);
        }
        catch
        {
            return [];
        }
    }

    private bool IsSelectionUnchanged(IReadOnlyList<string> paths)
    {
        if (paths.Count == 1 && _controller?.CurrentFile is { } current
            && string.Equals(paths[0], current.FullPath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(SelectionKey(paths), _lastSelectionKey, StringComparison.OrdinalIgnoreCase);
    }

    private static string SelectionKey(IEnumerable<string> paths) =>
        string.Join('\n', paths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase));

    /// <summary>按路径列表打开预览浮窗（托盘、命令行参数、单例转发）。</summary>
    public void ShowPreviewForPaths(IEnumerable<string> paths)
    {
        if (_disposed) return;

        var files = BuildEntries(paths);
        if (files.Count == 0) return;

        _lastSelectionKey = SelectionKey(files.Select(f => f.FullPath));
        bool wasOpen = _window is { Visible: true };
        bool wasVisible = IsPreviewVisible;
        PreviewWindowForm window = EnsureWindow();

        if (wasOpen)
            _controller!.AppendFiles(files);
        else
            _controller!.ResetFiles(files);

        if (wasVisible)
        {
            // 已经打开时只刷新内容，不抢焦点，方便继续在资源管理器里选下一个文件
            window.Show();
            return;
        }

        CursorScreen.Center(window);
        window.Show();
        window.Activate();
    }

    private PreviewWindowForm EnsureWindow()
    {
        if (_window is not null) return _window;

        _controller ??= new PreviewController(_settings, _backup);
        var window = new PreviewWindowForm(_controller, ClosePreview);
        window.FormClosed += OnWindowClosed;
        _window = window;
        return window;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (sender is PreviewWindowForm window)
            window.FormClosed -= OnWindowClosed;

        _window = null;
        _lastSelectionKey = "";

        if (_disposed) return;
        try { _controller?.DisposeContent(); } catch { /* 关闭路径不能抛 */ }
    }

    private static List<FileEntry> BuildEntries(IEnumerable<string> paths)
    {
        var files = new List<FileEntry>();
        foreach (string path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;

            if (Directory.Exists(path))
            {
                var di = new DirectoryInfo(path);
                files.Add(new FileEntry
                {
                    Name = di.Name,
                    FullPath = di.FullName,
                    IsDirectory = true,
                    LastWriteTime = di.LastWriteTime,
                });
                continue;
            }

            if (!File.Exists(path)) continue;
            var fi = new FileInfo(path);
            files.Add(new FileEntry
            {
                Name = fi.Name,
                FullPath = fi.FullName,
                Length = fi.Length,
                LastWriteTime = fi.LastWriteTime,
                Kind = FileTypeDetector.Detect(fi.FullName),
            });
        }
        return files;
    }

    public void ClosePreview()
    {
        if (_window is null) return;
        _window.Hide();
        _controller?.DisposeContent();
        _lastSelectionKey = "";
    }

    private static bool IsInputFocusOnTextBox(IntPtr window)
    {
        try
        {
            uint threadId = GetWindowThreadProcessId(window, out _);
            if (threadId == 0) return false;

            var info = new GUITHREADINFO { cbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() };
            if (!GetGUIThreadInfo(threadId, ref info)) return false;
            if (info.hwndFocus == IntPtr.Zero) return false;

            string? focusClass = GetWindowClassName(info.hwndFocus);
            return InputFocusClassifier.IsLikelyInputControl(focusClass);
        }
        catch
        {
            return false;
        }
    }

    private static string? GetWindowClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        int len = GetClassName(hwnd, sb, sb.Capacity);
        return len == 0 ? null : sb.ToString();
    }

    private static bool HasSystemModifier() =>
        IsKeyDown(VkMenu) || IsKeyDown(VkControl)
        || IsKeyDown(VkLWin) || IsKeyDown(VkRWin);

    private static bool IsKeyDown(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    private const int VkSpace = 0x20;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hotkeyRegistration.Dispose();
        _controller?.DisposeContent();
        try { _window?.Close(); } catch { /* ignore */ }
        _controller?.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public uint cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public RECT rcCaret;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
