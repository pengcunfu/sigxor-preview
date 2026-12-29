using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SigXorQuickLook.Infrastructure;

/// <summary>把窗口放到鼠标所在显示器的工作区中心（物理像素 + 该屏 DPI 换算）。</summary>
public static class CursorScreen
{
    private const uint MonitorDefaultToNearest = 2;
    private const int MdtEffectiveDpi = 0;

    public static void Center(Form window, double widthDip = 960, double heightDip = 680)
    {
        ArgumentNullException.ThrowIfNull(window);

        Screen screen = Screen.FromPoint(Cursor.Position);
        Rectangle area = screen.WorkingArea;
        double scale = GetScaleForPoint(area.Left + area.Width / 2, area.Top + area.Height / 2);

        int width = (int)Math.Round(widthDip * scale);
        int height = (int)Math.Round(heightDip * scale);
        int left = area.Left + Math.Max(0, (area.Width - width) / 2);
        int top = area.Top + Math.Max(0, (area.Height - height) / 2);

        if (window.WindowState == FormWindowState.Minimized)
            window.WindowState = FormWindowState.Normal;

        window.StartPosition = FormStartPosition.Manual;
        window.Bounds = new Rectangle(left, top, width, height);
    }

    public static double GetScaleForPoint(int x, int y)
    {
        try
        {
            IntPtr monitor = MonitorFromPoint(new NativePoint(x, y), MonitorDefaultToNearest);
            if (monitor == IntPtr.Zero)
                return 1.0;
            if (GetDpiForMonitor(monitor, MdtEffectiveDpi, out uint dpiX, out _) != 0 || dpiX == 0)
                return 1.0;
            return dpiX / 96.0;
        }
        catch
        {
            return 1.0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;

        public NativePoint(int x, int y)
        {
            X = x;
            Y = y;
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
}
