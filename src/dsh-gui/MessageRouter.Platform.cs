using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace DshGui;

/// <summary>版本 / harness 更新 / 内置 OCR。</summary>
partial class MessageRouter
{
    void HandleGetVersion(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var app = typeof(Program).Assembly.GetName().Version?.ToString() ?? "1.0.0";
        var harness = ReadHarnessVersion();
        Post(new { t = "version", id, app, harness });
    }

    void HandleUpdateHarness(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        _ = Task.Run(async () =>
        {
            var (ok, output) = await RunHarnessUpdate();
            Post(new { t = "update-result", id, ok, output });
        });
    }

    void HandleOcr(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var dataUrl = root.GetProperty("dataUrl").GetString();
        var engine = root.TryGetProperty("engine", out var en) && en.ValueKind == JsonValueKind.String ? en.GetString() : "windows";
        _ = Task.Run(async () =>
        {
            try
            {
                var comma = dataUrl.IndexOf(',');
                var b64 = comma >= 0 ? dataUrl.Substring(comma + 1) : dataUrl;
                string text;
                if (engine == "ollama")
                    text = await _ollama.OcrAsync(b64);
                else
                    text = await OcrBytesAsync(Convert.FromBase64String(b64));
                Post(new { t = "ocr-result", id, text });
            }
            catch (Exception ex)
            {
                Log.Warn("OCR 失败: " + ex.Message);
                Post(new { t = "ocr-result", id, text = "", error = ex.Message });
            }
        });
    }

    static string ReadHarnessVersion()
    {
        try
        {
            var pkg = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "npm", "node_modules", "@deepseek-ai", "dsh", "package.json");
            if (!File.Exists(pkg)) return "未安装";
            using var d = JsonDocument.Parse(File.ReadAllText(pkg));
            return d.RootElement.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "未知";
        }
        catch (Exception ex)
        {
            Log.Warn("读取 harness 版本失败: " + ex.Message);
            return "未知";
        }
    }

    static async Task<(bool ok, string output)> RunHarnessUpdate()
    {
        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/c npm install -g @deepseek-ai/dsh@latest 2>&1",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        try
        {
            using var proc = Process.Start(psi);
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(4));
            var output = await proc.StandardOutput.ReadToEndAsync(cts.Token);
            await proc.WaitForExitAsync(cts.Token);
            return (proc.ExitCode == 0, output);
        }
        catch (OperationCanceledException)
        {
            return (false, "更新超时（4 分钟）");
        }
        catch (Exception ex)
        {
            Log.Error("更新 harness 失败", ex);
            return (false, ex.Message);
        }
    }

    /// <summary>内置 OCR，走 Windows.Media.Ocr（无需外部模型/运行时）。</summary>
    static async Task<string> OcrBytesAsync(byte[] bytes)
    {
        using var ms = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(ms))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            writer.DetachStream();
        }
        ms.Seek(0);

        using var bitmap = await (await BitmapDecoder.CreateAsync(ms)).GetSoftwareBitmapAsync();

        Language lang = null;
        try
        {
            var langs = OcrEngine.AvailableRecognizerLanguages;
            foreach (var l in langs) { if (l.LanguageTag == "zh-Hans") { lang = l; break; } }
            if (lang == null) foreach (var l in langs) { if (l.LanguageTag.StartsWith("zh")) { lang = l; break; } }
            if (lang == null) foreach (var l in langs) { if (l.LanguageTag.StartsWith("en")) { lang = l; break; } }
            if (lang == null && langs.Count > 0) lang = langs[0];
        }
        catch (Exception ex) { Log.Warn("枚举 OCR 语言失败: " + ex.Message); }
        if (lang == null) return "";

        var engine = OcrEngine.TryCreateFromLanguage(lang);
        if (engine == null) return "";

        var result = await engine.RecognizeAsync(bitmap);
        return result.Text;
    }
}
