using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using SigXorQuickLook.Infrastructure;

namespace SigXorQuickLook.Services;

/// <summary>
/// 视频转码兜底：WebView2（Chromium）无法直接解码的容器 / 编码（HEVC MOV、MKV、AVI、WMV 等）
/// 交给内置 ffmpeg 转成 H.264 + AAC 的 MP4，写入 PreviewCache\Video 缓存后播放。
/// H.264 编码使用 Windows 自带的 Media Foundation 编码器（h264_mf），不依赖第三方编码库。
/// </summary>
public static class VideoTranscoder
{
    private static readonly TimeSpan CacheMaxAge = TimeSpan.FromDays(7);
    private static readonly object PruneGate = new();
    private static bool _pruned;

    /// <summary>转码结果：成功时 OutputPath 指向可播放的 MP4，失败时 Error 为可展示的原因。</summary>
    public sealed record Result(bool Ok, string? OutputPath, string? Error);

    public static string CacheDirectory => Path.Combine(AppPaths.PreviewCacheDirectory, "Video");

    /// <summary>按输入文件（路径 / 大小 / 修改时间）与转码器指纹生成缓存文件路径。</summary>
    public static string BuildCachePath(string filePath, long length, DateTime lastWriteUtc, string toolKey)
    {
        string seed = string.Create(
            CultureInfo.InvariantCulture,
            $"{filePath.ToLowerInvariant()}|{length}|{lastWriteUtc.Ticks}|{toolKey}");
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed)))[..24].ToLowerInvariant();
        return Path.Combine(CacheDirectory, key + ".mp4");
    }

    /// <summary>ffmpeg 参数：解码视频 / 音频 → H.264(MediaFoundation) + AAC，输出带 faststart 的 MP4。</summary>
    public static IReadOnlyList<string> BuildArguments(string inputPath, string outputPath) =>
    [
        "-hide_banner", "-nostdin", "-loglevel", "error", "-stats", "-y",
        "-i", inputPath,
        "-map", "0:v:0?", "-map", "0:a:0?", "-sn", "-dn",
        // 奇数分辨率会被 H.264 编码器拒绝，向下取偶；-vf 同时保留 ffmpeg 的自动旋转（手机竖拍）
        "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2",
        "-c:v", "h264_mf", "-rate_control", "quality", "-quality", "50", "-pix_fmt", "yuv420p",
        "-c:a", "aac", "-b:a", "160k", "-ac", "2",
        "-movflags", "+faststart",
        "-f", "mp4", outputPath,
    ];

    /// <summary>解析 ffmpeg -stats 输出行里的已编码时长（秒），如 "frame= 188 ... time=00:00:06.23 ..."。</summary>
    public static double? ParseProgressSeconds(string line)
    {
        int idx = line.IndexOf("time=", StringComparison.Ordinal);
        if (idx < 0) return null;
        ReadOnlySpan<char> span = line.AsSpan(idx + "time=".Length);
        int end = 0;
        while (end < span.Length && !char.IsWhiteSpace(span[end])) end++;
        span = span[..end];
        if (span.IsEmpty || span[0] == '-') return null;

        int c1 = span.IndexOf(':');
        if (c1 <= 0) return null;
        ReadOnlySpan<char> rest = span[(c1 + 1)..];
        int c2 = rest.IndexOf(':');
        if (c2 <= 0) return null;

        if (!int.TryParse(span[..c1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int hours)
            || !int.TryParse(rest[..c2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes)
            || !double.TryParse(rest[(c2 + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
            || hours < 0 || minutes < 0 || seconds < 0)
        {
            return null;
        }
        return hours * 3600.0 + minutes * 60.0 + seconds;
    }

    /// <summary>
    /// 转码（或命中已有缓存）为可播放的 MP4。取消时抛出 <see cref="OperationCanceledException"/>；
    /// 转码器缺失或 ffmpeg 失败以 <see cref="Result"/> 返回，不抛出。
    /// </summary>
    /// <param name="durationSeconds">源视频时长（秒），用于计算进度百分比；未知时传 null。</param>
    /// <param name="onProgress">进度回调（0~100），在调用方同步上下文中触发。</param>
    public static async Task<Result> TranscodeAsync(
        string inputPath, double? durationSeconds, Action<double>? onProgress, CancellationToken ct)
    {
        if (!File.Exists(inputPath))
            return new Result(false, null, "源文件不存在。");

        BundledTool? tool = BundledTools.Ffmpeg;
        if (tool is null)
            return new Result(false, null, "未找到内置视频转码器（ffmpeg），无法转码此视频。");

        var info = new FileInfo(inputPath);
        string cachePath = BuildCachePath(inputPath, info.Length, info.LastWriteTimeUtc, tool.Key);
        if (File.Exists(cachePath) && new FileInfo(cachePath).Length > 0)
        {
            PruneCacheOnce();
            return new Result(true, cachePath, null);
        }

        SynchronizationContext? progressContext = SynchronizationContext.Current;
        void ReportProgress(double percent)
        {
            if (onProgress is null) return;
            if (progressContext is not null)
                progressContext.Post(_ => onProgress(percent), null);
            else
                onProgress(percent);
        }

        AppPaths.EnsureCreated();
        Directory.CreateDirectory(CacheDirectory);
        string tempPath = Path.Combine(CacheDirectory, ".tmp-" + Guid.NewGuid().ToString("N") + ".mp4");
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = tool.Path,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = false,
                RedirectStandardError = true,
                RedirectStandardInput = false,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = CacheDirectory,
            };
            foreach (string argument in BuildArguments(inputPath, tempPath))
                psi.ArgumentList.Add(argument);

            using var process = new Process { StartInfo = psi };
            if (!process.Start())
                return new Result(false, null, "无法启动视频转码器。");

            using CancellationTokenRegistration registration = ct.Register(() =>
            {
                try
                {
                    if (!process.HasExited) process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // 进程已退出
                }
            });

            var errorLines = new List<string>();
            double lastPercent = -1;
            Task readStderr = Task.Run(async () =>
            {
                try
                {
                    while (await process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
                    {
                        double? seconds = ParseProgressSeconds(line);
                        if (seconds is not null && durationSeconds is > 0)
                        {
                            double percent = Math.Clamp(seconds.Value / durationSeconds.Value * 100.0, 0, 99);
                            if (percent - lastPercent >= 1)
                            {
                                lastPercent = percent;
                                ReportProgress(percent);
                            }
                        }
                        else if (seconds is null && !IsStatsLine(line) && !string.IsNullOrWhiteSpace(line))
                        {
                            errorLines.Add(line);
                            if (errorLines.Count > 20) errorLines.RemoveAt(0);
                        }
                    }
                }
                catch (ObjectDisposedException)
                {
                    // 进程对象已释放
                }
                catch (IOException)
                {
                    // 进程被终止时管道关闭
                }
            });

            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            await readStderr.ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            if (process.ExitCode != 0 || !File.Exists(tempPath) || new FileInfo(tempPath).Length == 0)
            {
                string? detail = LastMeaningfulLine(errorLines);
                TryDelete(tempPath);
                return new Result(false, null,
                    detail is null ? $"视频转码失败（ffmpeg 退出码 {process.ExitCode}）。" : $"视频转码失败：{detail}");
            }

            try
            {
                File.Move(tempPath, cachePath, overwrite: true);
            }
            catch (IOException) when (File.Exists(cachePath) && new FileInfo(cachePath).Length > 0)
            {
                // 另一实例已写出同内容缓存
                TryDelete(tempPath);
            }

            ReportProgress(100);
            PruneCacheOnce();
            return new Result(true, cachePath, null);
        }
        catch (OperationCanceledException)
        {
            TryDelete(tempPath);
            throw;
        }
        catch (Exception ex)
        {
            TryDelete(tempPath);
            return new Result(false, null, "视频转码失败：" + ex.Message);
        }
    }

    /// <summary>ffmpeg -stats 进度行以 frame= / size= 开头，不属于错误信息。</summary>
    private static bool IsStatsLine(string line) =>
        line.StartsWith("frame=", StringComparison.Ordinal)
        || line.StartsWith("size=", StringComparison.Ordinal);

    private static string? LastMeaningfulLine(IReadOnlyList<string> lines)
    {
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || IsStatsLine(line)) continue;
            return line.Length <= 300 ? line : line[..300];
        }
        return null;
    }

    private static void PruneCacheOnce()
    {
        lock (PruneGate)
        {
            if (_pruned) return;
            _pruned = true;
            try
            {
                if (!Directory.Exists(CacheDirectory)) return;
                DateTime threshold = DateTime.UtcNow - CacheMaxAge;
                foreach (string file in Directory.EnumerateFiles(CacheDirectory, "*.mp4"))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(file) < threshold)
                            File.Delete(file);
                    }
                    catch
                    {
                        // 正在播放的缓存无法删除，下次再清理
                    }
                }
            }
            catch
            {
                // 清理失败不影响转码
            }
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* ignore */ }
    }
}
