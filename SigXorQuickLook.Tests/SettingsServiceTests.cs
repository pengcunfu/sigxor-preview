using System.IO;
using System.Text.Json;
using SigXorQuickLook.Models;
using SigXorQuickLook.Services;

namespace SigXorQuickLook.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "SigXorQuickLookSettingsTests_" + Guid.NewGuid().ToString("N"));

    public SettingsServiceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch { /* ignore */ }
    }

    [Fact]
    public void Normalize_ClampsOutOfRangeValues()
    {
        var settings = new AppSettings
        {
            TextFontFamily = "  ",
            TextFontSize = 500,
            HexFontSize = double.NaN,
            BytesPerRow = 100,
            Preview = new PreviewSettings { OpenShortcut = "Ctrl+Space", CloseShortcut = "Shift" },
        };

        SettingsService.Normalize(settings);

        Assert.Equal("Consolas", settings.TextFontFamily);
        Assert.Equal(72, settings.TextFontSize);
        Assert.Equal(14, settings.HexFontSize);
        Assert.Equal(16, settings.BytesPerRow);
        Assert.Equal("Space", settings.Preview.OpenShortcut);
        Assert.Equal("Esc", settings.Preview.CloseShortcut);
    }

    [Fact]
    public void Normalize_KeepsValidValues()
    {
        var settings = new AppSettings
        {
            TextFontFamily = "Cascadia Mono",
            TextFontSize = 16,
            HexFontSize = 12,
            BytesPerRow = 24,
            Preview = new PreviewSettings { OpenShortcut = "Enter", CloseShortcut = "Tab" },
        };

        SettingsService.Normalize(settings);

        Assert.Equal("Cascadia Mono", settings.TextFontFamily);
        Assert.Equal(16, settings.TextFontSize);
        Assert.Equal(12, settings.HexFontSize);
        Assert.Equal(24, settings.BytesPerRow);
        Assert.Equal("Enter", settings.Preview.OpenShortcut);
        Assert.Equal("Tab", settings.Preview.CloseShortcut);
    }

    [Fact]
    public void TryImportLegacy_ImportsPreviewSettingsFromDevEnv()
    {
        string legacy = Path.Combine(_root, "legacy.json");
        File.WriteAllText(legacy, JsonSerializer.Serialize(new
        {
            TextFontFamily = "Consolas",
            TextFontSize = 15,
            HexFontSize = 16,
            BytesPerRow = 16,
            BackupEnabled = false,
            WordWrap = false,
            CheckUpdatesOnStartup = false,
            Preview = new { OpenShortcut = "Space", CloseShortcut = "Esc" },
        }));

        var target = new AppSettings();
        Assert.True(SettingsImporter.TryImportLegacy(legacy, target));
        Assert.Equal(15, target.TextFontSize);
        Assert.Equal(16, target.HexFontSize);
        Assert.False(target.BackupEnabled);
        Assert.False(target.WordWrap);
        Assert.False(target.CheckUpdatesOnStartup);
        Assert.Equal("Space", target.Preview.OpenShortcut);
    }

    [Fact]
    public void TryImportLegacy_ReturnsFalseWhenMissingOrInvalid()
    {
        var target = new AppSettings();
        Assert.False(SettingsImporter.TryImportLegacy(Path.Combine(_root, "missing.json"), target));

        string invalid = Path.Combine(_root, "invalid.json");
        File.WriteAllText(invalid, "not json");
        Assert.False(SettingsImporter.TryImportLegacy(invalid, target));
    }

    [Fact]
    public void SaveAndReload_RoundTripsSettings()
    {
        string path = Path.Combine(_root, "settings.json");
        var service = new SettingsService(path, Path.Combine(_root, "no-legacy.json"));
        service.Current.TextFontSize = 18;
        service.Current.Preview.CloseShortcut = "Tab";
        service.Save();

        var reloaded = new SettingsService(path, Path.Combine(_root, "no-legacy.json"));
        Assert.Equal(18, reloaded.Current.TextFontSize);
        Assert.Equal("Tab", reloaded.Current.Preview.CloseShortcut);
    }
}
