using System.Windows.Forms;
using SigXorQuickLook.Diagnostics;
using SigXorQuickLook.Infrastructure;
using SigXorQuickLook.Services;

namespace SigXorQuickLook;

/// <summary>
/// 自定义入口：先分发 --updater 更新/回滚助手模式（独立进程，不建窗口、不抢单实例锁），
/// 再分发 --quicklook-check 自检探针，最后按常规启动 WinForms 消息循环。
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "--updater", StringComparison.OrdinalIgnoreCase))
        {
            Environment.ExitCode = Updater.Run(args.Skip(1).ToArray());
            return Environment.ExitCode;
        }

        StartupHooks.ParseArgs(args);

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        int checkIndex = Array.FindIndex(args, a =>
            string.Equals(a, QuickLookDiagnostics.Argument, StringComparison.OrdinalIgnoreCase));
        if (checkIndex >= 0)
        {
            string report = checkIndex + 1 < args.Length ? args[checkIndex + 1] : "";
            var context = new DiagnosticsContext(report);
            Application.Run(context);
            return context.ExitCode;
        }

        string[] fileArgs = args
            .Where(a => !a.StartsWith("--", StringComparison.Ordinal))
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .Where(path => File.Exists(path) || Directory.Exists(path))
            .ToArray();

        if (!SingleInstance.TryStartAsPrimary())
        {
            if (fileArgs.Length > 0)
                SingleInstance.ForwardFilesToPrimary(fileArgs);
            return 0;
        }

        Application.Run(new QuickLookApp(args, fileArgs));
        return 0;
    }
}

/// <summary>解析更新器重启携带的命令行参数，供启动时提示「已更新 / 已回滚」。</summary>
public static class StartupHooks
{
    public static string? UpdatedTo { get; private set; }
    public static string? RolledBackFrom { get; private set; }
    public static string? RolledBackTo { get; private set; }
    public static bool ManualRollback { get; private set; }

    public static void ParseArgs(string[] args)
    {
        UpdatedTo = GetArg(args, "--updated-to");
        RolledBackFrom = GetArg(args, "--rollback-from");
        RolledBackTo = GetArg(args, "--rollback-to");
        ManualRollback = args.Contains("--manual-rollback", StringComparer.OrdinalIgnoreCase);
    }

    private static string? GetArg(string[] args, string key)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }
}
