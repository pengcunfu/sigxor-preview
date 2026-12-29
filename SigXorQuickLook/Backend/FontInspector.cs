using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using SigXorQuickLook.Core;
using SigXorQuickLook.Shell;

namespace SigXorQuickLook.Backend;

internal sealed record FontInfo(
    string Summary,
    string FamilyName,
    string FaceName,
    string? VersionText,
    bool CanPreview,
    string? Error,
    string? Format);

/// <summary>
/// 字体预览信息：解析 OpenType name 表取字体名 / 字重 / 版本（TTF / OTF / TTC / WOFF），
/// WOFF2 无法轻量解包时仅给出文件名；所有格式都交由浏览器 @font-face 渲染。
/// </summary>
internal static class FontInspector
{
    private sealed record NameEntry(int PlatformId, int LanguageId, int NameId, string Text);

    public static FontInfo Inspect(string path, string name, long length)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        string sizeText = FileEntry.FormatSize(length);
        string fallbackFamily = Path.GetFileNameWithoutExtension(path);
        string? format = ext switch
        {
            ".ttf" => "truetype",
            ".otf" => "opentype",
            ".woff" => "woff",
            ".woff2" => "woff2",
            ".ttc" => null,
            _ => null,
        };

        if (ext is ".woff2")
        {
            return new FontInfo(
                $"{fallbackFamily} · WOFF2 · {sizeText}",
                fallbackFamily, "WOFF2", null, true, null, format);
        }

        try
        {
            byte[] bytes = SharedFile.ReadAllBytes(path);
            byte[]? nameTable = ext switch
            {
                ".ttf" or ".otf" or ".ttc" => FindSfntNameTable(bytes),
                ".woff" => FindWoffNameTable(bytes),
                _ => null,
            };

            List<NameEntry> entries = nameTable is null ? [] : ParseNameTable(nameTable);
            string family = PickName(entries, [1, 16]) ?? fallbackFamily;
            string face = PickName(entries, [2, 17]) ?? ext.TrimStart('.').ToUpperInvariant();
            string? version = PickName(entries, [5]);

            string summary = family + (string.IsNullOrEmpty(face) ? "" : $" · {face}") + $" · {sizeText}";
            return new FontInfo(summary, family, face, version, true, null, format);
        }
        catch (Exception ex)
        {
            return new FontInfo(
                $"{fallbackFamily} · {sizeText}",
                fallbackFamily, ext.TrimStart('.').ToUpperInvariant(), null, false,
                $"无法加载字体：{ex.Message}", format);
        }
    }

    private static byte[]? FindSfntNameTable(byte[] bytes)
    {
        int sfnt = 0;
        if (bytes.Length >= 12 && bytes[0] == 't' && bytes[1] == 't' && bytes[2] == 'c' && bytes[3] == 'f')
        {
            uint firstOffset = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(12, 4));
            if (firstOffset >= bytes.Length) return null;
            sfnt = (int)firstOffset;
        }

        if (sfnt + 12 > bytes.Length) return null;
        int numTables = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(sfnt + 4, 2));
        int records = sfnt + 12;
        for (int i = 0; i < numTables; i++)
        {
            int record = records + i * 16;
            if (record + 16 > bytes.Length) break;
            if (bytes[record] == 'n' && bytes[record + 1] == 'a' && bytes[record + 2] == 'm' && bytes[record + 3] == 'e')
            {
                uint offset = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(record + 8, 4));
                uint length = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(record + 12, 4));
                if (offset + length > bytes.Length) return null;
                return bytes.AsSpan((int)offset, (int)length).ToArray();
            }
        }
        return null;
    }

    private static byte[]? FindWoffNameTable(byte[] bytes)
    {
        if (bytes.Length < 44 || bytes[0] != 'w' || bytes[1] != 'O' || bytes[2] != 'F' || bytes[3] != 'F')
            return null;

        int numTables = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(12, 2));
        int directory = 44;
        for (int i = 0; i < numTables; i++)
        {
            int record = directory + i * 20;
            if (record + 20 > bytes.Length) break;
            if (bytes[record] == 'n' && bytes[record + 1] == 'a' && bytes[record + 2] == 'm' && bytes[record + 3] == 'e')
            {
                uint offset = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(record + 4, 4));
                uint compLength = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(record + 8, 4));
                uint origLength = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(record + 12, 4));
                if (offset + compLength > bytes.Length) return null;
                byte[] data = bytes.AsSpan((int)offset, (int)compLength).ToArray();
                if (compLength >= origLength) return data;
                using var input = new MemoryStream(data);
                using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream((int)origLength);
                zlib.CopyTo(output);
                return output.ToArray();
            }
        }
        return null;
    }

    private static List<NameEntry> ParseNameTable(byte[] table)
    {
        var result = new List<NameEntry>();
        if (table.Length < 6) return result;

        int count = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(2, 2));
        int stringOffset = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(4, 2));
        for (int i = 0; i < count; i++)
        {
            int record = 6 + i * 12;
            if (record + 12 > table.Length) break;

            int platform = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(record, 2));
            int language = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(record + 4, 2));
            int nameId = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(record + 6, 2));
            int length = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(record + 8, 2));
            int offset = BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(record + 10, 2));
            int start = stringOffset + offset;
            if (start + length > table.Length || length <= 0) continue;

            ReadOnlySpan<byte> raw = table.AsSpan(start, length);
            string text;
            try
            {
                if (platform is 0 or 3)
                    text = Encoding.BigEndianUnicode.GetString(raw);
                else if (platform == 1)
                    text = Encoding.Latin1.GetString(raw);
                else
                    continue;
            }
            catch
            {
                continue;
            }

            text = text.Trim('\0', ' ');
            if (text.Length > 0)
                result.Add(new NameEntry(platform, language, nameId, text));
        }
        return result;
    }

    private static string? PickName(List<NameEntry> entries, int[] nameIds)
    {
        foreach (int nameId in nameIds)
        {
            List<NameEntry> matches = entries.Where(e => e.NameId == nameId).ToList();
            if (matches.Count == 0) continue;

            NameEntry? pick =
                matches.FirstOrDefault(e => e.PlatformId == 3 && e.LanguageId is 0x0804 or 0x0404 or 0x0C04 or 0x1004)
                ?? matches.FirstOrDefault(e => e.PlatformId == 3 && e.LanguageId == 0x0409)
                ?? matches.FirstOrDefault(e => e.PlatformId == 3)
                ?? matches.FirstOrDefault(e => e.PlatformId == 0)
                ?? matches[0];
            return pick.Text;
        }
        return null;
    }
}
