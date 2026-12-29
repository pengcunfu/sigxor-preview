using System.Drawing;
using System.Drawing.Imaging;

namespace SigXorQuickLook.Backend;

/// <summary>系统 GDI+ 解码非浏览器原生图片（TIFF / 部分 HEIC）并转为 PNG 字节。</summary>
internal static class ImageDecoder
{
    public static bool TryDecodeToPng(string path, out byte[] png, out string? error)
    {
        png = [];
        error = null;
        try
        {
            byte[] bytes = Shell.SharedFile.ReadAllBytes(path);
            using var input = new MemoryStream(bytes);
            using Image image = Image.FromStream(input, useEmbeddedColorManagement: false, validateImageData: true);
            using var output = new MemoryStream();
            image.Save(output, ImageFormat.Png);
            png = output.ToArray();
            return true;
        }
        catch (Exception ex)
        {
            error = $"图片加载失败：{ex.Message}";
            return false;
        }
    }
}
