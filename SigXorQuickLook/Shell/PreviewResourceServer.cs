using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using SigXorQuickLook.Core;

namespace SigXorQuickLook.Shell;

/// <summary>
/// 响应 https://ql-data.local/{token}/{action} 的请求：
/// raw（原始文件，支持 Range）、text（读取 / 保存文本）、render（Markdown 渲染）、
/// table（CSV 行）、entries（压缩包列表）、blob/{id}（内存块或导出的幻灯片画面）。
/// </summary>
internal sealed class PreviewResourceServer
{
    private readonly PreviewResourceStore _store;

    public PreviewResourceServer(PreviewResourceStore store) => _store = store;

    private static CoreWebView2Environment Env => WebEnvironment.Shared;

    private const string CorsHeaders =
        "Access-Control-Allow-Origin: " + WebEnvironment.AppOrigin + "\n" +
        "Access-Control-Allow-Methods: GET, POST, OPTIONS\n" +
        "Access-Control-Allow-Headers: Content-Type, Range\n" +
        "Access-Control-Expose-Headers: Content-Length, Content-Range, Accept-Ranges";

    public void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out Uri? uri)
                || !uri.Host.Equals(WebEnvironment.DataHost, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (string.Equals(e.Request.Method, "OPTIONS", StringComparison.OrdinalIgnoreCase))
            {
                e.Response = Env.CreateWebResourceResponse(null, 204, "No Content", CorsHeaders);
                return;
            }

            string[] segments = uri.AbsolutePath.Trim('/').Split('/');
            if (segments.Length < 2)
            {
                e.Response = NotFound();
                return;
            }

            PreviewResourceSet? set = _store.Find(segments[0]);
            if (set is null)
            {
                e.Response = NotFound();
                return;
            }

            string action = segments[1];
            string method = e.Request.Method;

            switch (action)
            {
                case "raw":
                    e.Response = ServeRawFile(e, set.FilePath);
                    return;

                case "text" when method.Equals("POST", StringComparison.OrdinalIgnoreCase):
                    ServeTextPost(e, set);
                    return;

                case "text":
                    ServeTextGet(e, set);
                    return;

                case "render" when method.Equals("POST", StringComparison.OrdinalIgnoreCase):
                    ServeRender(e, set);
                    return;

                case "table":
                    e.Response = ServeJson(set.CsvRowsJson);
                    return;

                case "entries":
                    e.Response = ServeJson(set.ArchiveEntriesJson);
                    return;

                case "blob" when segments.Length >= 3:
                    e.Response = ServeBlob(e, set, segments[2]);
                    return;

                default:
                    e.Response = NotFound();
                    return;
            }
        }
        catch (Exception ex)
        {
            e.Response = Env.CreateWebResourceResponse(
                new MemoryStream(Encoding.UTF8.GetBytes(ex.Message)),
                500, "Error",
                CorsHeaders + "\nContent-Type: text/plain; charset=utf-8");
        }
    }

    private static CoreWebView2WebResourceResponse NotFound() =>
        Env.CreateWebResourceResponse(null, 404, "Not Found", CorsHeaders);

    private static CoreWebView2WebResourceResponse ServeJson(string? json)
    {
        if (json is null) return NotFound();
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        return Env.CreateWebResourceResponse(
            new MemoryStream(bytes), 200, "OK",
            CorsHeaders + "\nContent-Type: application/json; charset=utf-8\nCache-Control: no-store");
    }

    /// <summary>原始文件流（含 Range），供媒体、PDF、Office、字体、图片与 SVG 使用。</summary>
    private static CoreWebView2WebResourceResponse ServeRawFile(CoreWebView2WebResourceRequestedEventArgs e, string path)
    {
        if (!File.Exists(path)) return NotFound();

        string mime = MimeMap.ForPath(path);
        string? rangeHeader = null;
        if (e.Request.Headers.Contains("Range"))
            rangeHeader = e.Request.Headers.GetHeader("Range");

        long total = new FileInfo(path).Length;
        RangeSpec? spec = RangeSpec.Parse(rangeHeader, total);

        if (spec is { } s)
        {
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Position = s.Start;
            long length = s.End - s.Start + 1;
            var body = new RangeStream(stream, length);
            string headers =
                CorsHeaders + "\n" +
                $"Content-Type: {mime}\nContent-Length: {length}\nAccept-Ranges: bytes\n" +
                $"Content-Range: bytes {s.Start}-{s.End}/{total}";
            return Env.CreateWebResourceResponse(body, 206, "Partial Content", headers);
        }
        else
        {
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            string headers =
                CorsHeaders + "\n" +
                $"Content-Type: {mime}\nContent-Length: {total}\nAccept-Ranges: bytes";
            return Env.CreateWebResourceResponse(stream, 200, "OK", headers);
        }
    }

    private static CoreWebView2WebResourceResponse ServeBlob(
        CoreWebView2WebResourceRequestedEventArgs e, PreviewResourceSet set, string id)
    {
        PreviewResourceSet.Blob? blob = set.FindBlob(id);
        if (blob is null) return NotFound();

        if (blob.Bytes is not null)
        {
            return Env.CreateWebResourceResponse(
                new MemoryStream(blob.Bytes), 200, "OK",
                CorsHeaders + $"\nContent-Type: {blob.Mime}\nContent-Length: {blob.Bytes.Length}\nCache-Control: no-store");
        }

        if (blob.FilePath is not null && File.Exists(blob.FilePath))
        {
            return ServeRawFile(e, blob.FilePath);
        }
        return NotFound();
    }

    private static async void ServeTextGet(CoreWebView2WebResourceRequestedEventArgs e, PreviewResourceSet set)
    {
        CoreWebView2Deferral deferral = e.GetDeferral();
        try
        {
            var (text, encoding) = await Task.Run(() => SharedFile.ReadText(set.FilePath));
            int index = Array.FindIndex(EncodingService.Options,
                option => option.Encoding.CodePage == encoding.CodePage);
            if (index < 0) index = 0;

            string json = Json.Serialize(new { text, encodingIndex = index });
            e.Response = ServeJson(json);
        }
        catch (Exception ex)
        {
            e.Response = ServeJson(Json.Serialize(new { error = ex.Message }));
        }
        finally
        {
            deferral.Complete();
        }
    }

    private static async void ServeTextPost(CoreWebView2WebResourceRequestedEventArgs e, PreviewResourceSet set)
    {
        CoreWebView2Deferral deferral = e.GetDeferral();
        try
        {
            string body = await ReadBodyAsync(e.Request.Content);
            string? error = null;
            if (!set.AllowTextSave)
            {
                error = "当前预览为只读，不能保存。";
            }
            else if (set.TextSave is null)
            {
                error = "没有可用的保存处理器。";
            }
            else
            {
                using JsonDocument document = JsonDocument.Parse(body);
                string text = Json.GetString(document.RootElement, "text") ?? "";
                int encodingIndex = Json.GetInt(document.RootElement, "encodingIndex", 0);
                error = await set.TextSave(text, encodingIndex);
            }

            e.Response = ServeJson(error is null
                ? Json.Serialize(new { ok = true })
                : Json.Serialize(new { ok = false, error }));
        }
        catch (Exception ex)
        {
            e.Response = ServeJson(Json.Serialize(new { ok = false, error = ex.Message }));
        }
        finally
        {
            deferral.Complete();
        }
    }

    private static async void ServeRender(CoreWebView2WebResourceRequestedEventArgs e, PreviewResourceSet set)
    {
        CoreWebView2Deferral deferral = e.GetDeferral();
        try
        {
            string body = await ReadBodyAsync(e.Request.Content);
            using JsonDocument document = JsonDocument.Parse(body);
            string text = Json.GetString(document.RootElement, "text") ?? "";
            (string? html, string? error) = await Task.Run(() =>
                set.RenderMarkdown is { } render
                    ? render(text)
                    : (null, "没有可用的渲染处理器。"));
            e.Response = ServeJson(error is null
                ? Json.Serialize(new { html })
                : Json.Serialize(new { error }));
        }
        catch (Exception ex)
        {
            e.Response = ServeJson(Json.Serialize(new { error = ex.Message }));
        }
        finally
        {
            deferral.Complete();
        }
    }

    private static async Task<string> ReadBodyAsync(Stream? stream)
    {
        if (stream is null) return "";
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
