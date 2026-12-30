using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using SigXorQuickLook.Infrastructure;

namespace SigXorQuickLook;

/// <summary>
/// 随程序嵌入的命令行辅助工具（当前只有视频转码用的 ffmpeg.exe）。
/// 与 WebAssets 同理：首次使用时把嵌入资源解压到
/// 文档\FNSoftware\SigXorQuickLook\Tools\{内容指纹}\，内容未变时同一目录直接复用，
/// 这样单文件 exe 无需附带外部文件也能正常工作。
/// </summary>
internal static class BundledTools
{
    private const string FfmpegResourceName = "tools/ffmpeg.exe";
    private const string FfmpegOverrideEnv = "SIGXORQUICKLOOK_FFMPEG";

    private static readonly Lazy<BundledTool?> FfmpegLazy =
        new(() => Resolve(FfmpegResourceName, "ffmpeg.exe", FfmpegOverrideEnv, "ffmpeg"),
            LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>内置 ffmpeg（路径 + 内容指纹）；资源缺失且无外部副本时返回 null。</summary>
    public static BundledTool? Ffmpeg => FfmpegLazy.Value;

    private static BundledTool? Resolve(string resourceName, string fileName, string overrideEnv, string folderPrefix)
    {
        // 联调 / 测试覆盖：直接使用指定的可执行文件
        string? overridden = Environment.GetEnvironmentVariable(overrideEnv);
        if (!string.IsNullOrWhiteSpace(overridden) && File.Exists(overridden))
        {
            string path = Path.GetFullPath(overridden);
            return new BundledTool(path, FileKey(path));
        }

        Assembly assembly = typeof(BundledTools).Assembly;
        using (Stream? probe = assembly.GetManifestResourceStream(resourceName))
        {
            if (probe is not null)
            {
                byte[] bytes;
                using (var memory = new MemoryStream())
                {
                    probe.CopyTo(memory);
                    bytes = memory.ToArray();
                }

                string hash = Convert.ToHexString(SHA256.HashData(bytes))[..16].ToLowerInvariant();
                string cacheParent = AppPaths.ToolsDirectory;
                string directory = Path.Combine(cacheParent, $"{folderPrefix}-{hash}");
                string target = Path.Combine(directory, fileName);
                if (File.Exists(target)) return new BundledTool(target, hash);

                AppPaths.EnsureCreated();
                Directory.CreateDirectory(directory);
                string staging = target + ".tmp-" + Guid.NewGuid().ToString("N");
                try
                {
                    File.WriteAllBytes(staging, bytes);
                    if (File.Exists(target))
                    {
                        TryDelete(staging);
                    }
                    else
                    {
                        try
                        {
                            File.Move(staging, target);
                        }
                        catch (IOException) when (File.Exists(target))
                        {
                            // 另一实例抢先完成了解压
                            TryDelete(staging);
                        }
                    }
                }
                catch
                {
                    TryDelete(staging);
                    throw;
                }

                PruneOldVersions(cacheParent, Path.GetFileName(directory), folderPrefix);
                return new BundledTool(target, hash);
            }
        }

        // 嵌入资源缺失（例如裁剪构建）：退回 exe 同目录的外部副本
        string beside = Path.Combine(AppContext.BaseDirectory, fileName);
        return File.Exists(beside) ? new BundledTool(beside, FileKey(beside)) : null;
    }

    private static string FileKey(string path)
    {
        var info = new FileInfo(path);
        return $"{info.Length:x}-{info.LastWriteTimeUtc.Ticks:x}";
    }

    private static void PruneOldVersions(string cacheParent, string keep, string folderPrefix)
    {
        try
        {
            DateTime threshold = DateTime.UtcNow.AddHours(-1);
            foreach (string dir in Directory.EnumerateDirectories(cacheParent, folderPrefix + "-*"))
            {
                if (string.Equals(Path.GetFileName(dir), keep, StringComparison.OrdinalIgnoreCase))
                    continue;
                try
                {
                    if (Directory.GetLastWriteTimeUtc(dir) < threshold)
                        Directory.Delete(dir, recursive: true);
                }
                catch
                {
                    // 被占用时忽略，下次再清理
                }
            }
        }
        catch
        {
            // 清理失败不影响功能
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* ignore */ }
    }
}

/// <summary>已就绪的内置工具：可执行文件路径与内容指纹（作为转码缓存键的一部分）。</summary>
internal sealed record BundledTool(string Path, string Key);
