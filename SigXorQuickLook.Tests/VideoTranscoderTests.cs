using System.Globalization;
using SigXorQuickLook.Services;

namespace SigXorQuickLook.Tests;

public class VideoTranscoderTests
{
    [Fact]
    public void BuildCachePath_IsDeterministicAndEndsWithMp4()
    {
        var mtime = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        string first = VideoTranscoder.BuildCachePath(@"C:\Videos\clip.mov", 12345, mtime, "tool-a");
        string second = VideoTranscoder.BuildCachePath(@"C:\Videos\clip.mov", 12345, mtime, "tool-a");

        Assert.Equal(first, second);
        Assert.EndsWith(".mp4", first);
        Assert.StartsWith(VideoTranscoder.CacheDirectory, first);
    }

    [Fact]
    public void BuildCachePath_ChangesWithFileOrToolChanges()
    {
        var mtime = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        string baseline = VideoTranscoder.BuildCachePath(@"C:\Videos\clip.mov", 100, mtime, "tool-a");

        Assert.NotEqual(baseline, VideoTranscoder.BuildCachePath(@"C:\Videos\other.mov", 100, mtime, "tool-a"));
        Assert.NotEqual(baseline, VideoTranscoder.BuildCachePath(@"C:\Videos\clip.mov", 101, mtime, "tool-a"));
        Assert.NotEqual(baseline, VideoTranscoder.BuildCachePath(@"C:\Videos\clip.mov", 100, mtime.AddSeconds(1), "tool-a"));
        Assert.NotEqual(baseline, VideoTranscoder.BuildCachePath(@"C:\Videos\clip.mov", 100, mtime, "tool-b"));
    }

    [Fact]
    public void BuildArguments_TranscodesToH264AacMp4()
    {
        IReadOnlyList<string> args = VideoTranscoder.BuildArguments(@"C:\in\sample.mov", @"C:\out\temp.mp4");
        string joined = string.Join(' ', args);

        Assert.Contains("-i C:\\in\\sample.mov", joined);
        Assert.Contains("-c:v h264_mf", joined);
        Assert.Contains("-c:a aac", joined);
        Assert.Contains("-movflags +faststart", joined);
        Assert.Contains("-stats", joined);
        Assert.Equal(@"C:\out\temp.mp4", args[^1]);
    }

    [Theory]
    [InlineData("frame=  111 fps=0.0 q=-0.0 size=    2560KiB time=00:00:03.66 bitrate=5719.6kbits/s speed=7.33x", 3.66)]
    [InlineData("frame=  188 fps=182.4 q=-0.0 Lsize=    5990KiB time=01:02:03.50 bitrate=6345.7kbits/s", 3723.50)]
    [InlineData("size=    2560KiB time=00:00:00.00 bitrate=N/A", 0.0)]
    [InlineData("frame=    0 fps=0.0 q=0.0 size=       0KiB time=N/A bitrate=N/A", null)]
    [InlineData("frame=    0 fps=0.0 q=0.0 size=       0KiB time=-00:00:01.00 bitrate=N/A", null)]
    [InlineData("Error opening output file out.mp4", null)]
    public void ParseProgressSeconds_ReadsStatsTime(string line, double? expected)
    {
        double? actual = VideoTranscoder.ParseProgressSeconds(line);

        if (expected is null)
        {
            Assert.Null(actual);
        }
        else
        {
            Assert.NotNull(actual);
            Assert.Equal(expected.Value, actual!.Value, precision: 6);
        }
    }

    [Fact]
    public void ParseProgressSeconds_UsesInvariantCulture()
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal(2.5, VideoTranscoder.ParseProgressSeconds("frame=25 time=00:00:02.50 bitrate=1.0kbits/s")!.Value, precision: 6);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
