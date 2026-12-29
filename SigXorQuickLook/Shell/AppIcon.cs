using System.Drawing;
using System.Windows.Forms;
using System.Reflection;

namespace SigXorQuickLook.Shell;

/// <summary>窗口与托盘图标：优先读嵌入的 icon.ico，失败时退回 exe 关联图标。</summary>
internal static class AppIcon
{
    public static Icon? LoadSmall()
    {
        try
        {
            using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.ico");
            if (stream is not null)
                return new Icon(stream, SystemInformation.SmallIconSize);
        }
        catch
        {
            // 回退到 exe 图标
        }

        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                return Icon.ExtractAssociatedIcon(exe);
        }
        catch
        {
            // 回退到系统默认图标
        }
        return null;
    }

    public static Icon? LoadWindowIcon()
    {
        try
        {
            using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.ico");
            if (stream is not null)
                return new Icon(stream);
        }
        catch
        {
            // ignore
        }
        return LoadSmall();
    }
}
