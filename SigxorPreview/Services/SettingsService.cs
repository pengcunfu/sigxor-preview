using System.IO;
using System.Text.Json;
using SigxorPreview.Core.Toolkit;
using SigxorPreview.Infrastructure;
using SigxorPreview.Models;

namespace SigxorPreview.Services;

/// <summary>设置读写服务。</summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
    };

    private readonly object _lock = new();
    private readonly string _settingsPath;
    private readonly string[] _legacySettingsPaths;
    private AppSettings? _current;

    public SettingsService(string? settingsPath = null, string[]? legacySettingsPaths = null)
    {
        _settingsPath = settingsPath ?? AppPaths.SettingsPath;
        _legacySettingsPaths = legacySettingsPaths
            ??
            [
                Path.Combine(AppPaths.PreviousProductDataDirectory, "settings.json"),
                Path.Combine(AppPaths.LegacyProductDataDirectory, "settings.json"),
                Path.Combine(AppPaths.LegacySigXorDataDirectory, "settings.json"),
            ];
    }

    public AppSettings Current
    {
        get
        {
            lock (_lock)
            {
                if (_current is not null) return _current;

                if (File.Exists(_settingsPath))
                {
                    try
                    {
                        string json = File.ReadAllText(_settingsPath);
                        _current = JsonSerializer.Deserialize<AppSettings>(json, ReadOptions);
                    }
                    catch
                    {
                        // 设置损坏时回退默认值
                    }
                }

                if (_current is null)
                {
                    _current = new AppSettings();
                    foreach (string legacyPath in _legacySettingsPaths)
                    {
                        if (SettingsImporter.TryImportLegacy(legacyPath, _current)) break;
                    }
                }

                Normalize(_current);
                return _current;
            }
        }
    }

    /// <summary>把设置规整到合法范围（损坏值回退默认）。纯函数，供单元测试。</summary>
    public static void Normalize(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Preview ??= new PreviewSettings();

        if (string.IsNullOrWhiteSpace(settings.TextFontFamily))
            settings.TextFontFamily = "Consolas";
        else
            settings.TextFontFamily = settings.TextFontFamily.Trim();

        settings.TextFontSize = ClampFontSize(settings.TextFontSize, 8, 72, 13);
        settings.HexFontSize = ClampFontSize(settings.HexFontSize, 8, 32, 14);
        if (settings.BytesPerRow < 8 || settings.BytesPerRow > 32)
            settings.BytesPerRow = 16;

        settings.Preview.OpenShortcut = ShortcutDefinition.NormalizePreviewShortcut(
            settings.Preview.OpenShortcut, ShortcutDefinition.PreviewSpace);
        settings.Preview.CloseShortcut = ShortcutDefinition.NormalizePreviewShortcut(
            settings.Preview.CloseShortcut, ShortcutDefinition.PreviewEscape);
    }

    private static double ClampFontSize(double value, double min, double max, double fallback)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return fallback;
        return Math.Clamp(value, min, max);
    }

    public void Save()
    {
        lock (_lock)
        {
            if (_current is null) return;
            Normalize(_current);
            AppPaths.EnsureCreated();
            string json = JsonSerializer.Serialize(_current, WriteOptions);
            string temp = _settingsPath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _settingsPath, overwrite: true);
        }
    }
}

/// <summary>首次启动时从改名前的 SigxorQuickLook、更早的 SigXorQuickLook 与 DevEnv / SigXor 的 settings.json 导入预览设置。</summary>
public static class SettingsImporter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static bool TryImportLegacy(string legacySettingsPath, AppSettings target)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(legacySettingsPath) || !File.Exists(legacySettingsPath))
                return false;

            string json = File.ReadAllText(legacySettingsPath);
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            AppSettings? legacy = document.RootElement.Deserialize<AppSettings>(Options);
            if (legacy is null)
                return false;

            target.TextFontFamily = legacy.TextFontFamily;
            target.TextFontSize = legacy.TextFontSize;
            target.HexFontSize = legacy.HexFontSize;
            target.BytesPerRow = legacy.BytesPerRow;
            target.BackupEnabled = legacy.BackupEnabled;
            target.WordWrap = legacy.WordWrap;
            target.CheckUpdatesOnStartup = legacy.CheckUpdatesOnStartup;
            if (legacy.Preview is not null)
                target.Preview = legacy.Preview;
            return true;
        }
        catch
        {
            return false;
        }
    }
}
