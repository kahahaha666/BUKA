using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace DshGui;

/// <summary>
/// Bundled, isolated Ollama: downloads a portable Ollama into the app's own
/// data directory, runs it on a non-default port with its own models dir, so it
/// never touches a user's existing Ollama (default 11434 / ~/.ollama).
/// The download goes through the shared DownloadManager (mirrors + resume).
/// </summary>
class OllamaManager : IDisposable
{
    const int PORT = 11435;
    readonly string _root;
    readonly string _binPath;
    readonly string _modelsDir;
    Process _proc;
    HttpClient _http;
    string _baseUrl = "http://127.0.0.1:" + PORT;

    public OllamaManager(string root)
    {
        _root = root;
        _binPath = Path.Combine(root, "ollama", "ollama.exe");
        _modelsDir = Path.Combine(root, "ollama-models");
    }

    public bool Installed => File.Exists(_binPath);
    public bool Running => _proc != null && !_proc.HasExited;
    public string ZipPath => Path.Combine(_root, "ollama.zip");
    /// <summary>魔搭下载的 GGUF 文件暂存目录（导入 Ollama 前放这里）。</summary>
    public string GgufDir => Path.Combine(_root, "gguf");

    public async Task<string> GetDownloadUrlAsync()
    {
        using var hc = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        hc.DefaultRequestHeaders.UserAgent.ParseAdd("dsh-gui");
        var json = await hc.GetStringAsync("https://api.github.com/repos/ollama/ollama/releases/latest");
        using var doc = JsonDocument.Parse(json);
        // 按运行时架构优先选资产：arm64 用 arm64 版，找不到则回退 amd64（x64 模拟）。
        var isArm64 = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
            == System.Runtime.InteropServices.Architecture.Arm64;
        var preferred = isArm64 ? "ollama-windows-arm64.zip" : "ollama-windows-amd64.zip";
        var fallback = isArm64 ? "ollama-windows-amd64.zip" : "ollama-windows-arm64.zip";
        foreach (var asset in new[] { preferred, fallback })
        {
            foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                if (a.GetProperty("name").GetString() == asset)
                    return a.GetProperty("browser_download_url").GetString();
            }
        }
        throw new Exception("找不到 Ollama 便携版下载地址（amd64/arm64）");
    }

    public void ExtractOllama(string zipPath)
    {
        var tmp = Path.Combine(_root, "ollama-tmp");
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        ZipFile.ExtractToDirectory(zipPath, tmp);
        var target = Path.Combine(_root, "ollama");
        if (Directory.Exists(target)) Directory.Delete(target, true);
        Directory.Move(tmp, target);
        if (File.Exists(zipPath)) File.Delete(zipPath);
    }

    public async Task StartAsync()
    {
        if (Running) return;
        if (!Installed) throw new Exception("内置 Ollama 尚未安装，请先点「安装内置 Ollama」");
        var psi = new ProcessStartInfo
        {
            FileName = _binPath,
            Arguments = "serve",
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.Environment["OLLAMA_HOST"] = "127.0.0.1:" + PORT;
        psi.Environment["OLLAMA_MODELS"] = _modelsDir;
        psi.Environment["OLLAMA_ORIGINS"] = "*";
        psi.Environment["OLLAMA_KEEP_ALIVE"] = "5m";
        _proc = Process.Start(psi);
        _http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        Log.Info("启动内置 Ollama, port=" + PORT);

        for (int i = 0; i < 240; i++)
        {
            if (_proc.HasExited)
            {
                Log.Error("Ollama 启动失败（退出码 " + _proc.ExitCode + "）");
                throw new Exception("Ollama 启动失败（退出码 " + _proc.ExitCode + "）");
            }
            try
            {
                var r = await _http.GetAsync(_baseUrl + "/api/version");
                if (r.IsSuccessStatusCode)
                {
                    Log.Info("Ollama 已就绪");
                    return;
                }
            }
            catch { }
            await Task.Delay(250);
        }
        Log.Error("Ollama 启动超时");
        throw new Exception("Ollama 启动超时");
    }

    public async Task<string> ListModelsAsync()
    {
        if (!Running) return "[]";   // do NOT auto-start here; the user starts it explicitly
        try { return await _http.GetStringAsync(_baseUrl + "/api/tags"); }
        catch { return "[]"; }
    }

    public async Task PullAsync(string name, Func<string, Task> onLine)
    {
        if (!Running) await StartAsync();
        var body = JsonSerializer.Serialize(new { name, stream = true });
        using var req = new HttpRequestMessage(HttpMethod.Post, _baseUrl + "/api/pull")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        using var stream = await resp.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);
        while (true)
        {
            var line = await reader.ReadLineAsync();
            if (line == null) break;
            if (line.Length > 0) await onLine(line);
        }
    }

    public void Stop()
    {
        try { if (_proc != null && !_proc.HasExited) _proc.Kill(true); } catch { }
        _proc = null;
    }

    /// <summary>用内置 Ollama 视觉模型识别图片文字（需要已下载 vision 模型，如 llama3.2-vision）。</summary>
    public async Task<string> OcrAsync(string base64Image)
    {
        if (!Running) await StartAsync();
        var model = await PickVisionModelAsync();
        var body = JsonSerializer.Serialize(new
        {
            model,
            prompt = "请识别这张图片中的所有文字，直接输出识别到的文字内容，不要任何解释。",
            images = new[] { base64Image },
            stream = false
        });
        using var req = new HttpRequestMessage(HttpMethod.Post, _baseUrl + "/api/generate")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        using var resp = await _http.SendAsync(req);
        var json = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("response", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : "";
    }

    async Task<string> PickVisionModelAsync()
    {
        var json = await ListModelsAsync();
        using var doc = JsonDocument.Parse(json);
        var models = new List<string>();
        if (doc.RootElement.TryGetProperty("models", out var arr))
        {
            foreach (var m in arr.EnumerateArray())
            {
                var name = m.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                if (name != null) models.Add(name);
            }
        }
        foreach (var prefer in new[] { "llama3.2-vision", "qwen2.5vl", "minicpm-v", "llava", "bakllava", "moondream" })
        {
            var hit = models.Find(m => m.Contains(prefer));
            if (hit != null) return hit;
        }
        if (models.Count > 0) return models[0];
        throw new Exception("未找到可用视觉模型，请先在「本地模型」下载（如 llama3.2-vision）");
    }

    /// <summary>从已安装模型里挑一个 embedding 模型（供知识库向量化用）。</summary>
    public async Task<string> PickEmbeddingModelAsync()
    {
        var json = await ListModelsAsync();
        using var doc = JsonDocument.Parse(json);
        var models = new List<string>();
        if (doc.RootElement.TryGetProperty("models", out var arr))
        {
            foreach (var m in arr.EnumerateArray())
            {
                var name = m.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                if (name != null) models.Add(name);
            }
        }
        foreach (var prefer in new[]
        {
            "nomic-embed-text", "bge-m3", "bge-large-zh", "bge-", "mxbai-embed",
            "snowflake-arctic-embed", "all-minilm", "embed",
        })
        {
            var hit = models.Find(m => m.Contains(prefer));
            if (hit != null) return hit;
        }
        throw new Exception("未找到 embedding 模型，请先在「本地模型」下载（如 nomic-embed-text / bge-m3）");
    }

    /// <summary>用内置 Ollama 生成文本向量。未启动会自动启动；失败抛异常（调用方回退关键词检索）。</summary>
    public async Task<float[]> EmbedAsync(string text)
    {
        if (!Running) await StartAsync();
        var model = await PickEmbeddingModelAsync();
        var body = JsonSerializer.Serialize(new { model, input = text ?? "" });
        using var req = new HttpRequestMessage(HttpMethod.Post, _baseUrl + "/api/embed")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        using var resp = await _http.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        if (doc.RootElement.TryGetProperty("embeddings", out var arr) && arr.GetArrayLength() > 0)
        {
            var result = new List<float>();
            foreach (var x in arr[0].EnumerateArray()) result.Add(x.GetSingle());
            return result.ToArray();
        }
        throw new Exception("embedding 响应为空");
    }

    /// <summary>把本地 GGUF 文件通过 Modelfile 导入内置 Ollama（ollama create）。</summary>
    public async Task CreateFromGgufAsync(string ggufPath, string name)
    {
        if (!Running) await StartAsync();
        var modelfile = Path.Combine(_root, "Modelfile-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".txt");
        await File.WriteAllTextAsync(modelfile, "FROM \"" + ggufPath.Replace("\\", "/") + "\"\n", Encoding.UTF8);
        var psi = new ProcessStartInfo
        {
            FileName = _binPath,
            Arguments = "create \"" + name + "\" -f \"" + modelfile + "\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.Environment["OLLAMA_HOST"] = "127.0.0.1:" + PORT;
        psi.Environment["OLLAMA_MODELS"] = _modelsDir;
        try
        {
            using var proc = Process.Start(psi);
            var stderr = await proc.StandardError.ReadToEndAsync();
            _ = await proc.StandardOutput.ReadToEndAsync();
            await proc.WaitForExitAsync();
            try { File.Delete(modelfile); } catch { }
            if (proc.ExitCode != 0)
                throw new Exception("ollama create 失败：" + (stderr.Trim().Length > 0 ? stderr.Trim() : "退出码 " + proc.ExitCode));
            Log.Info("GGUF 已导入 Ollama: " + name);
        }
        catch
        {
            try { File.Delete(modelfile); } catch { }
            throw;
        }
    }

    public void Dispose()
    {
        Log.Info("释放 OllamaManager");
        Stop();
        try { _http?.Dispose(); } catch { }
    }
}
