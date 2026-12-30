using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using SigxorPreview.Backend;
using SigxorPreview.Services;
using SigxorPreview.Shell;
using S = DocumentFormat.OpenXml.Spreadsheet;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace SigxorPreview.Diagnostics;

/// <summary>
/// 自检入口：一次跑完三组探针（窗口与 SPA 加载、预览内容渲染、主题切换）。
/// 用法：SigxorPreview.exe --preview-check [报告路径]
/// </summary>
public static class PreviewDiagnostics
{
    public const string Argument = "--preview-check";

    public static async Task<int> RunAllAsync(string reportPath)
    {
        var app = new PreviewApp([], [], diagnostics: true);
        int failures = 0;
        try
        {
            ProbeOutput.Section("=== 1/3 窗口与视图加载 ===");
            failures += await WindowProbeAsync(app);

            ProbeOutput.Section("=== 2/3 预览内容渲染 ===");
            failures += await PreviewProbeAsync(app);

            ProbeOutput.Section("=== 3/3 主题切换 ===");
            failures += await ThemeProbeAsync(app);
        }
        catch (Exception ex)
        {
            failures++;
            ProbeOutput.Line("FATAL " + ex);
        }
        finally
        {
            app.ShutdownForDiagnostics();
        }

        ProbeOutput.Blank();
        ProbeOutput.Line(failures == 0 ? "全部通过" : $"共 {failures} 项失败");

        string text = ProbeOutput.Flush();
        try
        {
            File.WriteAllText(
                string.IsNullOrWhiteSpace(reportPath) ? "preview-check.txt" : reportPath,
                text);
        }
        catch
        {
            // 报告写不出去不影响退出码
        }

        return failures == 0 ? 0 : 1;
    }

    private static void Check(ref int failures, string name, bool ok, string? detail = null)
    {
        if (!ok) failures++;
        ProbeOutput.Line($"{(ok ? "OK    " : "FAIL  ")}{name}{(detail is null ? "" : ": " + detail)}");
    }

    private static async Task<bool> WaitForAsync(Func<bool> condition, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
            await Task.Delay(25);
        return condition();
    }

    private static JsonElement ToElement(object? value) =>
        JsonDocument.Parse(Json.Serialize(value)).RootElement.Clone();

    private static async Task<JsonElement?> WaitForSelectorAsync(WebShellWindow window, string selector, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            try
            {
                JsonElement? res = await window.InvokeJsAsync("probe.query", new { selector });
                if (res is { ValueKind: JsonValueKind.Object } value
                    && value.TryGetProperty("exists", out JsonElement exists)
                    && exists.ValueKind == JsonValueKind.True)
                {
                    return value.Clone();
                }
            }
            catch
            {
                // 页面尚未就绪时重试
            }
            await Task.Delay(150);
        }
        return null;
    }

    private static void CreateDocx(string path)
    {
        using WordprocessingDocument document = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        MainDocumentPart main = document.AddMainDocumentPart();
        main.Document = new W.Document(new W.Body(
            new W.Paragraph(new W.Run(new W.Text("Hello Office")))));
        main.Document.Save();
    }

    private static void CreateXlsx(string path)
    {
        using SpreadsheetDocument document = SpreadsheetDocument.Create(path, SpreadsheetDocumentType.Workbook);
        WorkbookPart workbookPart = document.AddWorkbookPart();
        workbookPart.Workbook = new S.Workbook();
        WorksheetPart worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
        worksheetPart.Worksheet = new S.Worksheet(new S.SheetData(
            new S.Row(
                new S.Cell { CellReference = "A1", DataType = S.CellValues.InlineString, InlineString = new S.InlineString(new S.Text("Name")) },
                new S.Cell { CellReference = "B1", DataType = S.CellValues.InlineString, InlineString = new S.InlineString(new S.Text("Age")) }),
            new S.Row(
                new S.Cell { CellReference = "A2", DataType = S.CellValues.InlineString, InlineString = new S.InlineString(new S.Text("Alice")) },
                new S.Cell { CellReference = "B2", DataType = S.CellValues.InlineString, InlineString = new S.InlineString(new S.Text("30")) })));
        worksheetPart.Worksheet.Save();
        S.Sheets sheets = workbookPart.Workbook.AppendChild(new S.Sheets());
        sheets.Append(new S.Sheet
        {
            Id = workbookPart.GetIdOfPart(worksheetPart),
            SheetId = 1,
            Name = "Sheet1",
        });
        workbookPart.Workbook.Save();
    }

    // ---------- 1/3 窗口与 SPA 加载 ----------

    private static async Task<int> WindowProbeAsync(PreviewApp app)
    {
        int failures = 0;

        Check(ref failures, "WebView2 运行时可用", WebEnvironment.IsRuntimeAvailable());

        app.ShowMainWindow();
        MainWindowForm? main = app.MainWindow;
        bool mainReady = main is not null && await WaitForAsync(() => main.IsUiReady, 20_000);
        Check(ref failures, "主窗口加载（SPA ui.ready）", mainReady);

        if (mainReady && main is not null)
        {
            try
            {
                JsonElement? theme = await main.InvokeJsAsync("probe.getTheme");
                Check(ref failures, "主窗口网页桥接可调用", theme is { ValueKind: JsonValueKind.Object });
            }
            catch (Exception ex)
            {
                Check(ref failures, "主窗口网页桥接可调用", false, ex.Message);
            }
        }

        string path = Path.Combine(Path.GetTempPath(), "sigxor-preview-probe.txt");
        File.WriteAllText(path, "sigxor preview probe");
        try
        {
            ShellPreviewService? service = app.PreviewService;
            if (service is null)
            {
                Check(ref failures, "预览服务初始化", false);
                return failures;
            }

            service.ShowPreviewForPaths([path]);
            bool visible = await WaitForAsync(
                () => service.IsPreviewVisible && service.Window is { IsUiReady: true }, 20_000);
            Check(ref failures, "预览浮窗打开并加载", visible);

            PreviewWindowForm? first = service.Window;
            if (visible && first is not null)
            {
                // 模拟 Alt+F4 / 任务栏关闭：已关闭的窗口不能再次 Show，必须能重建
                first.Close();
                await WaitForAsync(() => !service.IsPreviewVisible, 3_000);
                Check(ref failures, "关闭后不再被视为可见", !service.IsPreviewVisible);

                service.ShowPreviewForPaths([path]);
                bool reopened = await WaitForAsync(
                    () => service.IsPreviewVisible && service.Window is { IsUiReady: true }, 20_000);
                Check(ref failures, "关闭后可重新打开预览", reopened);

                PreviewWindowForm? second = service.Window;
                if (reopened && second is not null)
                {
                    // 模拟 Win+D / Win+↓：最小化不应让后续空格失效
                    second.WindowState = FormWindowState.Minimized;
                    await Task.Delay(120);
                    Check(ref failures, "最小化后不再被视为可见", !service.IsPreviewVisible);

                    service.ShowPreviewForPaths([path]);
                    bool restored = await WaitForAsync(
                        () => service.IsPreviewVisible && second.WindowState == FormWindowState.Normal, 5_000);
                    Check(ref failures, "最小化后可恢复显示", restored);
                }
            }

            service.ClosePreview();
        }
        finally
        {
            try { File.Delete(path); } catch { /* ignore */ }
        }

        return failures;
    }

    // ---------- 2/3 预览内容渲染 ----------

    private static async Task<int> PreviewProbeAsync(PreviewApp app)
    {
        int failures = 0;
        ShellPreviewService? preview = app.PreviewService;
        PreviewController? controller = preview?.Controller;
        if (preview is null || controller is null)
        {
            Check(ref failures, "预览服务初始化", false);
            return failures;
        }

        var renderedSignal = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? lastError = null;

        controller.Rendered += (_, view) => renderedSignal.TrySetResult(view);
        controller.RenderError += (_, error) =>
        {
            lastError = error;
            renderedSignal.TrySetResult("__error__");
        };

        async Task<bool> WaitForViewAsync(string expected, int timeoutMs = 20_000)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Task completed = await Task.WhenAny(renderedSignal.Task, Task.Delay(250));
                if (completed != renderedSignal.Task) continue;

                string view = await renderedSignal.Task;
                if (view == "__error__")
                {
                    ProbeOutput.Line($"      渲染错误：{lastError}");
                    return false;
                }
                if (view == expected) return true;

                // loading 或上一个文件的迟到渲染：继续等待目标视图
                renderedSignal = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            return false;
        }

        async Task ProbeViewAsync(string name, string path, string expected)
        {
            renderedSignal = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            lastError = null;
            preview.ShowPreviewForPaths([path]);
            bool ok = await WaitForViewAsync(expected);
            Check(ref failures, $"预览 {name}", ok,
                ok ? expected : $"期望 {expected}" + (lastError is null ? "" : $"，错误：{lastError}"));
        }

        string dir = Path.Combine(Path.GetTempPath(), "sigxor-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string subDir = Path.Combine(dir, "sub");
        Directory.CreateDirectory(subDir);
        File.WriteAllText(Path.Combine(subDir, "sub.txt"), "sub folder\n", new UTF8Encoding(false));

        try
        {
            string Write(string fileName, string content)
            {
                string path = Path.Combine(dir, fileName);
                File.WriteAllText(path, content, new UTF8Encoding(false));
                return path;
            }

            string textPath = Write("sample.txt", "hello devbox\nline2\n");
            await ProbeViewAsync("文本", textPath, "text");
            if (preview.Window is { } textWindow)
            {
                try
                {
                    bool backupBefore = app.Settings.Current.BackupEnabled;
                    app.Settings.Current.BackupEnabled = false;
                    try
                    {
                        JsonElement? set = await textWindow.InvokeJsAsync("probe.setEditorText", new { text = "edited by probe\n" });
                        JsonElement? dirty = await textWindow.InvokeJsAsync("probe.isDirty");
                        JsonElement? saved = await textWindow.InvokeJsAsync("probe.saveCurrent");
                        string content = File.ReadAllText(textPath);
                        Check(ref failures, "文本保存回写",
                            set?.ValueKind == JsonValueKind.True
                            && dirty?.ValueKind == JsonValueKind.True
                            && saved?.ValueKind == JsonValueKind.True
                            && content == "edited by probe\n",
                            $"content={content.Trim()}");
                    }
                    finally
                    {
                        app.Settings.Current.BackupEnabled = backupBefore;
                    }
                }
                catch (Exception ex)
                {
                    Check(ref failures, "文本保存回写", false, ex.Message);
                }
            }
            await ProbeViewAsync("代码", Write("sample.cs", "namespace X { public class Y { } }\n"), "text");
            await ProbeViewAsync("Markdown", Write("sample.md", "# 标题\n\n正文 **加粗**\n"), "markdown");
            if (preview.Window is { } markdownWindow)
            {
                try
                {
                    // 默认即为渲染视图，无需点击「渲染」
                    JsonElement? heading = await WaitForSelectorAsync(markdownWindow, "#pv-content .md-body h1", 8_000);
                    Check(ref failures, "Markdown 默认渲染视图",
                        heading is { } h
                        && h.GetProperty("text").GetString()?.Contains("标题") == true);

                    JsonElement? outline = await markdownWindow.InvokeJsAsync("probe.query", new { selector = "#pv-content .md-outline-item" });
                    Check(ref failures, "Markdown 大纲",
                        outline is { ValueKind: JsonValueKind.Object } o
                        && o.GetProperty("count").GetInt32() >= 1
                        && o.GetProperty("text").GetString()?.Contains("标题") == true);

                    JsonElement? found = await markdownWindow.InvokeJsAsync("probe.find", new { query = "加粗" });
                    JsonElement? mark = await WaitForSelectorAsync(markdownWindow, "#pv-content mark.ql-find-hit", 3_000);
                    Check(ref failures, "Markdown 查找（Ctrl+F）",
                        found is { ValueKind: JsonValueKind.Object } f
                        && f.GetProperty("total").GetInt32() >= 1
                        && mark is not null);
                    await markdownWindow.InvokeJsAsync("probe.findClose");
                }
                catch (Exception ex)
                {
                    Check(ref failures, "Markdown 渲染视图", false, ex.Message);
                }
            }
            await ProbeViewAsync("网页", Write("sample.html", "<html><body><h1>hi</h1></body></html>"), "web");
            await ProbeViewAsync("CSV", Write("sample.csv", "name,age\nAlice,30\nBob,25\n"), "csv");
            await ProbeViewAsync("SVG",
                Write("sample.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"10\" height=\"10\"><rect width=\"10\" height=\"10\"/></svg>"),
                "svg");
            await ProbeViewAsync("JSON", Write("sample.json", "{ \"a\": 1 }"), "text");
            await ProbeViewAsync("YAML", Write("sample.yaml", "apiVersion: v1\nkind: ConfigMap\nmetadata:\n  name: 测试配置\n"), "text");
            await ProbeViewAsync("无扩展名 YAML", Write("manifest", "---\napiVersion: v1\nkind: Pod\n"), "text");

            string binPath = Path.Combine(dir, "sample.bin");
            File.WriteAllBytes(binPath, [0x00, 0x01, 0x02, 0xFF, 0xFE]);
            await ProbeViewAsync("二进制（十六进制）", binPath, "hex");

            try
            {
                using JsonDocument readDoc = JsonDocument.Parse("{\"offset\":0,\"count\":5}");
                object? read = await controller.HandleHexAsync("hex.read", readDoc.RootElement);
                Check(ref failures, "十六进制读取", ToElement(read).GetProperty("hex").GetString() == "000102FFFE");

                using JsonDocument findDoc = JsonDocument.Parse("{\"pattern\":\"FFFE\",\"from\":0,\"direction\":1}");
                object? found = await controller.HandleHexAsync("hex.find", findDoc.RootElement);
                JsonElement foundEl = ToElement(found);
                Check(ref failures, "十六进制搜索",
                    foundEl.GetProperty("found").GetBoolean() && foundEl.GetProperty("offset").GetInt64() == 3);

                using JsonDocument writeDoc = JsonDocument.Parse("{\"offset\":1,\"hex\":\"AA\",\"insert\":false}");
                await controller.HandleHexAsync("hex.write", writeDoc.RootElement);
                using JsonDocument read2Doc = JsonDocument.Parse("{\"offset\":0,\"count\":5}");
                object? afterWrite = await controller.HandleHexAsync("hex.read", read2Doc.RootElement);
                Check(ref failures, "十六进制覆盖写入", ToElement(afterWrite).GetProperty("hex").GetString() == "00AA02FFFE");

                using JsonDocument deleteDoc = JsonDocument.Parse("{\"offset\":1,\"count\":1}");
                object? afterDelete = await controller.HandleHexAsync("hex.delete", deleteDoc.RootElement);
                Check(ref failures, "十六进制删除", ToElement(afterDelete).GetProperty("length").GetInt64() == 4);
            }
            catch (Exception ex)
            {
                Check(ref failures, "十六进制后端交互", false, ex.Message);
            }

            string pngPath = Path.Combine(dir, "sample.png");
            using (var bitmap = new Bitmap(8, 8))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.CornflowerBlue);
                bitmap.Save(pngPath, ImageFormat.Png);
            }
            await ProbeViewAsync("图片", pngPath, "image");

            string zipPath = Path.Combine(dir, "sample.zip");
            using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                ZipArchiveEntry entry = zip.CreateEntry("hello.txt");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("hello");
            }
            await ProbeViewAsync("压缩包", zipPath, "archive");

            string? fontPath = new[]
            {
                @"C:\Windows\Fonts\arial.ttf",
                @"C:\Windows\Fonts\segoeui.ttf",
                @"C:\Windows\Fonts\msyh.ttc",
            }.FirstOrDefault(File.Exists);
            if (fontPath is not null)
                await ProbeViewAsync("字体", fontPath, "font");

            string docxPath = Path.Combine(dir, "sample.docx");
            CreateDocx(docxPath);
            await ProbeViewAsync("Word 文档", docxPath, "office");
            if (preview.Window is { } officeWindow)
            {
                JsonElement? word = await WaitForSelectorAsync(officeWindow, "#pv-content .office-word .w-p", 10_000);
                Check(ref failures, "Word 结构化渲染",
                    word is { } w && w.GetProperty("text").GetString()?.Contains("Hello Office") == true);

                await officeWindow.InvokeJsAsync("probe.click", new { selector = "#pv-content .seg button:nth-child(2)" });
                JsonElement? wordWeb = await WaitForSelectorAsync(officeWindow, "#pv-content .office-web.docx", 15_000);
                Check(ref failures, "Word 网页引擎渲染",
                    wordWeb is { } ww && ww.GetProperty("text").GetString()?.Contains("Hello Office") == true);
            }

            string xlsxPath = Path.Combine(dir, "sample.xlsx");
            CreateXlsx(xlsxPath);
            await ProbeViewAsync("Excel 工作簿", xlsxPath, "office");
            if (preview.Window is { } sheetWindow)
            {
                JsonElement? sheet = await WaitForSelectorAsync(sheetWindow, "#pv-content .office-sheet-tb", 10_000);
                Check(ref failures, "Excel 结构化渲染", sheet is not null);

                await sheetWindow.InvokeJsAsync("probe.click", new { selector = "#pv-content .seg button:nth-child(2)" });
                JsonElement? sheetWeb = await WaitForSelectorAsync(sheetWindow, "#pv-content .office-web.xlsx table", 15_000);
                Check(ref failures, "Excel 网页引擎渲染",
                    sheetWeb is { } sw && sw.GetProperty("text").GetString()?.Contains("Alice") == true);
            }

            await ProbeViewAsync("文件夹", dir, "folder");
            try
            {
                using JsonDocument navDoc = JsonDocument.Parse(Json.Serialize(new { path = subDir }));
                object? navState = await controller.HandleFolderAsync("folder.navigate", navDoc.RootElement);
                JsonElement navEl = ToElement(navState);
                bool hasSub = navEl.GetProperty("entries").EnumerateArray()
                    .Any(e => e.GetProperty("name").GetString() == "sub.txt");
                Check(ref failures, "文件夹进入子目录", hasSub);

                using JsonDocument upDoc = JsonDocument.Parse("{}");
                object? upState = await controller.HandleFolderAsync("folder.up", upDoc.RootElement);
                JsonElement upEl = ToElement(upState);
                Check(ref failures, "文件夹返回上级",
                    string.Equals(upEl.GetProperty("currentDirectory").GetString(), dir, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex)
            {
                Check(ref failures, "文件夹导航交互", false, ex.Message);
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }

        preview.ClosePreview();
        return failures;
    }

    // ---------- 3/3 主题切换 ----------

    private static async Task<int> ThemeProbeAsync(PreviewApp app)
    {
        int failures = 0;
        app.ShowMainWindow();
        MainWindowForm? main = app.MainWindow;
        if (main is null || !await WaitForAsync(() => main.IsUiReady, 20_000))
        {
            Check(ref failures, "主窗口就绪", false);
            return failures;
        }

        static (bool Dark, string Background, string Text) Read(JsonElement? element)
        {
            if (element is not { ValueKind: JsonValueKind.Object } value)
                return (false, "", "");
            bool dark = value.TryGetProperty("dark", out JsonElement darkElement)
                        && darkElement.ValueKind == JsonValueKind.True;
            string background = value.TryGetProperty("background", out JsonElement bg) ? bg.GetString() ?? "" : "";
            string text = value.TryGetProperty("text", out JsonElement tx) ? tx.GetString() ?? "" : "";
            return (dark, background, text);
        }

        static (int R, int G, int B) ParseRgb(string value)
        {
            string digits = new(value.Where(c => char.IsDigit(c) || c == ',' || c == '.' || c == ' ').ToArray());
            string[] parts = digits.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3
                && double.TryParse(parts[0], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double r)
                && double.TryParse(parts[1], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double g)
                && double.TryParse(parts[2], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double b))
            {
                return ((int)r, (int)g, (int)b);
            }
            return (-1, -1, -1);
        }

        (bool dark, string background, string text) = Read(await main.InvokeJsAsync("probe.getTheme"));
        (int lightR, _, _) = ParseRgb(background);
        Check(ref failures, "默认浅色主题背景为浅色", !dark && lightR > 0xB0, $"背景 = {background}");

        await main.InvokeJsAsync("theme.set", new { dark = true });
        (bool dark2, string background2, string text2) = Read(await main.InvokeJsAsync("probe.getTheme"));
        (int darkR, _, _) = ParseRgb(background2);
        Check(ref failures, "深色主题切换生效", dark2 && darkR >= 0 && darkR < 0x40, $"背景 = {background2}");
        Check(ref failures, "深色主题文字颜色变化", text != text2, $"浅={text} 深={text2}");

        await main.InvokeJsAsync("theme.set", new { dark = false });
        (bool dark3, string background3, string _) = Read(await main.InvokeJsAsync("probe.getTheme"));
        Check(ref failures, "切回浅色恢复", !dark3 && background3 == background, $"恢复后={background3} 原始={background}");

        return failures;
    }
}
