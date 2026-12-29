using System.Windows.Forms;

namespace SigXorQuickLook.Diagnostics;

/// <summary>自检模式的消息循环：启动后异步跑完三组探针，写出报告并按结果退出。</summary>
internal sealed class DiagnosticsContext : ApplicationContext
{
    private readonly string _reportPath;
    private readonly System.Windows.Forms.Timer _timer;

    public int ExitCode { get; private set; }

    public DiagnosticsContext(string reportPath)
    {
        _reportPath = reportPath;
        _timer = new System.Windows.Forms.Timer { Interval = 50 };
        _timer.Tick += async (_, _) =>
        {
            _timer.Stop();
            _timer.Dispose();
            try
            {
                ExitCode = await QuickLookDiagnostics.RunAllAsync(_reportPath);
            }
            catch (Exception ex)
            {
                ProbeOutput.Line("FATAL " + ex);
                ExitCode = 1;
            }
            finally
            {
                ExitThread();
            }
        };
        _timer.Start();
    }
}
