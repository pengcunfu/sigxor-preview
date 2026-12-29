using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace SigXorQuickLook.Infrastructure;

/// <summary>单实例：二次启动时通过命名事件唤醒已有主窗，并可通过命名管道转发要预览的文件。</summary>
internal static class SingleInstance
{
    private const string MutexName = @"Local\FNSoftware.SigXorQuickLook.SingleInstance";
    private const string ActivateEventName = @"Local\FNSoftware.SigXorQuickLook.Activate";
    private const string FilePipeName = @"Local\FNSoftware.SigXorQuickLook.FilePipe";

    private static Mutex? _mutex;
    private static EventWaitHandle? _activateEvent;
    private static CancellationTokenSource? _cts;
    private static CancellationTokenSource? _fileCts;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint dwProcessId);

    public static bool TryStartAsPrimary()
    {
        _mutex = new Mutex(true, MutexName, out bool createdNew);
        if (createdNew)
        {
            _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
            return true;
        }

        try
        {
            using EventWaitHandle activate = EventWaitHandle.OpenExisting(ActivateEventName);
            AllowSetForegroundWindow(0xffffffff);
            activate.Set();
        }
        catch
        {
            // 主实例尚未挂上监听：忽略
        }

        _mutex.Dispose();
        _mutex = null;
        return false;
    }

    /// <summary>二次启动时把要打开的文件路径转给主实例。</summary>
    public static bool ForwardFilesToPrimary(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
            return false;

        try
        {
            using var pipe = new NamedPipeClientStream(".", FilePipeName, PipeDirection.Out);
            pipe.Connect(2000);

            string payload = string.Join('\n', paths);
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(payload);
            pipe.Write(BitConverter.GetBytes(bytes.Length), 0, 4);
            pipe.Write(bytes, 0, bytes.Length);
            pipe.Flush();

            AllowSetForegroundWindow(0xffffffff);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void StartFileListener(Action<Action> post, Action<string[]> onFiles)
    {
        _fileCts = new CancellationTokenSource();
        CancellationToken token = _fileCts.Token;
        _ = Task.Run(() => RunFileListenerAsync(post, onFiles, token), token);
    }

    private static async Task RunFileListenerAsync(Action<Action> post, Action<string[]> onFiles, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(
                    FilePipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);

                byte[] lenBytes = new byte[4];
                await pipe.ReadExactlyAsync(lenBytes, token).ConfigureAwait(false);

                int length = BitConverter.ToInt32(lenBytes, 0);
                if (length <= 0 || length > 1024 * 1024)
                    continue;

                byte[] payload = new byte[length];
                await pipe.ReadExactlyAsync(payload, token).ConfigureAwait(false);

                string text = System.Text.Encoding.UTF8.GetString(payload);
                string[] paths = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                if (paths.Length > 0)
                    post(() => onFiles(paths));
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                try
                {
                    await Task.Delay(200, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    public static void StartActivateListener(Action<Action> post, Action activate)
    {
        if (_activateEvent is null)
            return;

        _cts = new CancellationTokenSource();
        CancellationToken token = _cts.Token;
        EventWaitHandle handle = _activateEvent;
        _ = Task.Run(() =>
        {
            WaitHandle[] handles = [handle, token.WaitHandle];
            while (!token.IsCancellationRequested)
            {
                int index;
                try
                {
                    index = WaitHandle.WaitAny(handles);
                }
                catch
                {
                    break;
                }

                if (index != 0) break;
                try
                {
                    post(activate);
                }
                catch
                {
                    break;
                }
            }
        }, token);
    }

    public static void Dispose()
    {
        try { _cts?.Cancel(); } catch { }
        try { _cts?.Dispose(); } catch { }
        try { _fileCts?.Cancel(); } catch { }
        try { _fileCts?.Dispose(); } catch { }
        try { _activateEvent?.Dispose(); } catch { }
        try
        {
            _mutex?.ReleaseMutex();
            _mutex?.Dispose();
        }
        catch { }

        _cts = null;
        _fileCts = null;
        _activateEvent = null;
        _mutex = null;
    }
}
