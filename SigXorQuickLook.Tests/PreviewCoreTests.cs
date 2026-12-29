using System.Globalization;
using SigXorQuickLook.Core;
using SigXorQuickLook.Core.Csv;

namespace SigXorQuickLook.Tests;

public sealed class PreviewCoreTests
{
    [Theory]
    [InlineData("a.txt", ContentKind.Text)]
    [InlineData("a.cs", ContentKind.Code)]
    [InlineData("a.md", ContentKind.Markdown)]
    [InlineData("a.html", ContentKind.WebPage)]
    [InlineData("a.csv", ContentKind.Csv)]
    [InlineData("a.png", ContentKind.Image)]
    [InlineData("a.svg", ContentKind.Svg)]
    [InlineData("a.zip", ContentKind.Archive)]
    [InlineData("a.ttf", ContentKind.Font)]
    [InlineData("a.docx", ContentKind.Document)]
    [InlineData("a.mp3", ContentKind.Audio)]
    [InlineData("a.mp4", ContentKind.Video)]
    [InlineData("a.pdf", ContentKind.Pdf)]
    public void FileTypeDetector_DetectsByExtension(string name, ContentKind expected)
    {
        Assert.Equal(expected, FileTypeDetector.Detect(name));
    }

    [Fact]
    public void HexFormat_FormatsSpacedAndCompact()
    {
        byte[] data = [0x48, 0x65, 0x6C, 0x6C, 0x6F];
        Assert.Equal("48 65 6C 6C 6F", HexFormat.ToHexSpaced(data));
        Assert.Equal("48656C6C6F", HexFormat.ToHexCompact(data));
        Assert.Equal("0000001A", HexFormat.FormatOffset(0x1A));
    }

    [Fact]
    public void CsvTableParser_ParsesQuotedFields()
    {
        var table = CsvTableParser.Parse("name,note\n\"Alice\",\"a, b\"\nBob,\"say \"\"hi\"\"\"\n");

        Assert.Equal(["name", "note"], table.Headers);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal("a, b", table.Rows[0][1]);
        Assert.Equal("say \"hi\"", table.Rows[1][1]);
    }

    [Fact]
    public void VersionText_ComparesSemver()
    {
        Assert.True(VersionText.TryParse("1.2.3-beta", out VersionText parsed));
        Assert.Equal(new VersionText(1, 2, 3), parsed);
        Assert.True(VersionText.TryParse("0.10.0", out VersionText newer));
        Assert.True(VersionText.TryParse("0.9.9", out VersionText older));
        Assert.True(newer > older);
    }

    [Fact]
    public void EncodingService_DetectsUtf8AndGbk()
    {
        byte[] utf8 = System.Text.Encoding.UTF8.GetBytes("你好 world");
        Assert.Equal("utf-8", EncodingService.Detect(utf8).WebName.ToLowerInvariant());

        byte[] gbk = System.Text.Encoding.GetEncoding("GBK").GetBytes("中文测试");
        Assert.Equal(54936, EncodingService.Detect(gbk).CodePage);
    }

    [Fact]
    public void FormatSize_UsesInvariantCulture()
    {
        CultureInfo original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var entry = new FileEntry { Name = "a", FullPath = "a", Length = 1536 };
            Assert.Equal("1.5 KB", entry.SizeText);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void PreviewTextZoom_ClampsAndResets()
    {
        PreviewTextZoom_Reset();
        Assert.Equal(13, SigXorQuickLook.Services.PreviewTextZoom.Resolve(13));
        Assert.Equal(72, SigXorQuickLook.Services.PreviewTextZoom.Set(200));
        Assert.Equal(72, SigXorQuickLook.Services.PreviewTextZoom.Resolve(13));
        SigXorQuickLook.Services.PreviewTextZoom.Reset();
        Assert.Equal(13, SigXorQuickLook.Services.PreviewTextZoom.Resolve(13));
    }

    private static void PreviewTextZoom_Reset() => SigXorQuickLook.Services.PreviewTextZoom.Reset();
}
