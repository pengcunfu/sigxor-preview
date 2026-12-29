using SigXorQuickLook.Core;
using SigXorQuickLook.Core.Toolkit;

namespace SigXorQuickLook.Tests;

public sealed class PreviewHistoryTests
{
    private static FileEntry File(string path) => new() { Name = Path.GetFileName(path), FullPath = path };

    [Fact]
    public void Reset_AndMove_ExposesPosition()
    {
        var history = new PreviewHistory();
        history.Reset([File(@"C:\a.txt"), File(@"C:\b.txt"), File(@"C:\c.txt")]);

        Assert.Equal(3, history.Count);
        Assert.Equal("1 / 3", history.PositionText);
        Assert.False(history.CanGoPrevious);
        Assert.True(history.CanGoNext);

        Assert.True(history.MoveNext());
        Assert.Equal("2 / 3", history.PositionText);
        Assert.True(history.CanGoPrevious);
        Assert.True(history.MoveNext());
        Assert.False(history.MoveNext());
        Assert.True(history.MovePrevious());
        Assert.Equal(@"C:\b.txt", history.Current!.FullPath);
    }

    [Fact]
    public void Append_DeduplicatesExistingPath()
    {
        var history = new PreviewHistory();
        history.Reset([File(@"C:\a.txt"), File(@"C:\b.txt")]);
        history.Append([File(@"C:\a.txt")]);

        Assert.Equal(2, history.Count);
        Assert.Equal(@"C:\a.txt", history.Current!.FullPath);
        Assert.False(history.CanGoNext);
    }

    [Fact]
    public void SingleItem_HasEmptyPositionText()
    {
        var history = new PreviewHistory();
        history.Reset([File(@"C:\a.txt")]);
        Assert.Equal(string.Empty, history.PositionText);
    }

    [Fact]
    public void ShortcutDefinition_NormalizesPreviewKeys()
    {
        Assert.Equal("Space", ShortcutDefinition.NormalizePreviewShortcut(null, ShortcutDefinition.PreviewSpace));
        Assert.Equal("Esc", ShortcutDefinition.NormalizePreviewShortcut("Escape", ShortcutDefinition.PreviewEscape));
        Assert.Equal("Esc", ShortcutDefinition.NormalizePreviewShortcut("Ctrl+Esc", ShortcutDefinition.PreviewEscape));
        Assert.Equal("F12", ShortcutDefinition.NormalizePreviewShortcut("f12", ShortcutDefinition.PreviewSpace));
        Assert.Equal("空格", ShortcutDefinition.FormatPreviewShortcut("Space"));
        Assert.Equal("回车", ShortcutDefinition.FormatPreviewShortcut("Enter"));
        Assert.Equal(0x20, ShortcutDefinition.ToPreviewVirtualKey("Space", 0));
        Assert.Equal(0x1B, ShortcutDefinition.ToPreviewVirtualKey("Esc", 0));
    }

    [Theory]
    [InlineData(0x12, false, 0xA4)]
    [InlineData(0x12, true, 0xA5)]
    [InlineData(0x11, true, 0xA3)]
    [InlineData(0x11, false, 0xA2)]
    [InlineData(0x10, true, 0xA1)]
    [InlineData(0x10, false, 0xA0)]
    public void NormalizeModifierKeyMapsGenericModifiersToSide(int virtualKey, bool extended, int expected)
    {
        Assert.Equal(expected, ShortcutDefinition.NormalizeModifierKey(virtualKey, extended));
    }
}
