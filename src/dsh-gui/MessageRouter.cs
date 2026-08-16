using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace DshGui;

/// <summary>
/// 把 WebView2 前端消息路由到后端能力（harness RPC / Ollama / 下载 / OCR / 更新）。
/// 实例运行在 UI 线程，耗时操作一律切到 Task.Run，回推用 SynchronizationContext.Post。
/// </summary>
class MessageRouter
{
    readonly WebView2 _wv;
    readonly SynchronizationContext _ui;
    readonly Form _form;
    readonly HarnessBackend _backend;
    readonly OllamaManager _ollama;
    readonly DownloadManager _downloads;
    readonly SkillMarket _market;
    readonly KnowledgeBase _kb;

    public MessageRouter(WebView2 wv, SynchronizationContext ui, Form form,
        HarnessBackend backend, OllamaManager ollama, DownloadManager downloads, SkillMarket market)
    {
        _wv = wv;
        _ui = ui;
        _form = form;
        _backend = backend;
        _ollama = ollama;
        _downloads = downloads;
        _market = market;
        _kb = new KnowledgeBase(ollama);
    }

    /// <summary>处理一条来自前端的消息（JSON 字符串）。</summary>
    public void Handle(string raw)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(raw); }
        catch (Exception ex)
        {
            Log.Warn("忽略无法解析的前端消息: " + ex.Message);
            return;
        }

        using (doc)
        {
            var root = doc.RootElement;

            // 窗口控制以纯字符串到达。
            if (root.ValueKind == JsonValueKind.String)
            {
                HandleWindowCommand(root.GetString());
                return;
            }

            if (root.ValueKind != JsonValueKind.Object) return;
            var t = root.TryGetProperty("t", out var tEl) ? tEl.GetString() : null;

            switch (t)
            {
                case "rpc": HandleRpc(root); return;
                case "respond": HandleRespond(root); return;
                case "open": HandleOpenStream(root); return;
                case "close": HandleCloseStream(root); return;
                case "get-version": HandleGetVersion(root); return;
                case "update-harness": HandleUpdateHarness(root); return;
                case "ocr": HandleOcr(root); return;
                case "ollama-status": HandleOllamaStatus(root); return;
                case "ollama-install": HandleOllamaInstall(root); return;
                case "ollama-start": HandleOllamaStart(root); return;
                case "ollama-pull": HandleOllamaPull(root); return;
                case "dl-pause": _downloads.Pause(root.GetProperty("taskId").GetString()); return;
                case "dl-resume": _downloads.Resume(root.GetProperty("taskId").GetString()); return;
                case "dl-cancel": _downloads.Cancel(root.GetProperty("taskId").GetString()); return;
                case "dl-list": HandleDlList(root); return;
                case "skill-search": HandleSkillSearch(root); return;
                case "skill-install": HandleSkillInstall(root); return;
                case "mcp-search": HandleMcpSearch(root); return;
                case "mcp-install": HandleMcpInstall(root); return;
                case "provider-save": HandleProviderSave(root); return;
                case "provider-discover": HandleProviderDiscover(root); return;
                case "search": HandleSearch(root); return;
                case "github-test": HandleGithubTest(root); return;
                case "kb-list": HandleKbList(root); return;
                case "kb-upload": HandleKbUpload(root); return;
                case "kb-delete": HandleKbDelete(root); return;
                case "kb-search": HandleKbSearch(root); return;
                case "file-extract": HandleFileExtract(root); return;
                case "secret-encrypt": HandleSecretEncrypt(root); return;
                case "secret-decrypt": HandleSecretDecrypt(root); return;
                case "backup-export": HandleBackupExport(root); return;
                case "backup-import": HandleBackupImport(root); return;
                default:
                    Log.Warn("未知消息类型: " + (t ?? "<null>"));
                    return;
            }
        }
    }

    void HandleWindowCommand(string cmd)
    {
        switch (cmd)
        {
            case "close": _form.Close(); break;
            case "minimize": _form.WindowState = FormWindowState.Minimized; break;
            case "maximize":
                _form.WindowState = _form.WindowState == FormWindowState.Maximized
                    ? FormWindowState.Normal : FormWindowState.Maximized;
                break;
            case "drag":
                NativeMethods.ReleaseCapture();
                NativeMethods.SendMessage(_form.Handle, NativeMethods.WM_NCLBUTTONDOWN, (IntPtr)NativeMethods.HTCAPTION, IntPtr.Zero);
                break;
            case "pin": _form.TopMost = !_form.TopMost; break;
            case "resize:l": StartResize(NativeMethods.HTLEFT); break;
            case "resize:r": StartResize(NativeMethods.HTRIGHT); break;
            case "resize:t": StartResize(NativeMethods.HTTOP); break;
            case "resize:b": StartResize(NativeMethods.HTBOTTOM); break;
            case "resize:tl": StartResize(NativeMethods.HTTOPLEFT); break;
            case "resize:tr": StartResize(NativeMethods.HTTOPRIGHT); break;
            case "resize:bl": StartResize(NativeMethods.HTBOTTOMLEFT); break;
            case "resize:br": StartResize(NativeMethods.HTBOTTOMRIGHT); break;
        }
    }

    void StartResize(int hitTest)
    {
        if (_form.WindowState != FormWindowState.Normal) return;
        NativeMethods.ReleaseCapture();
        NativeMethods.SendMessage(_form.Handle, NativeMethods.WM_NCLBUTTONDOWN, (IntPtr)hitTest, IntPtr.Zero);
    }

    void HandleRpc(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var method = root.GetProperty("method").GetString();
        var payload = root.TryGetProperty("payload", out var p) ? p.Clone() : default;
        _ = Task.Run(async () =>
        {
            try
            {
                var result = await _backend.RpcAsync(method, payload);
                PostRaw("{\"t\":\"rpc\",\"id\":" + JsonSerializer.Serialize(id) + ",\"result\":" + result + "}");
            }
            catch (Exception ex)
            {
                Log.Warn("RPC 失败 method=" + method + ": " + ex.Message);
                Post(new { t = "rpc-err", id, error = ex.Message });
            }
        });
    }

    void HandleRespond(JsonElement root)
    {
        var rpcId = root.GetProperty("rpcId").GetString();
        var value = root.TryGetProperty("value", out var v) ? v.Clone() : default;
        _ = Task.Run(async () =>
        {
            try { await _backend.RespondAsync(rpcId, value); }
            catch (Exception ex) { Log.Warn("应答失败 rpcId=" + rpcId + ": " + ex.Message); }
        });
    }

    void HandleOpenStream(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var stream = root.GetProperty("stream").GetString();
        _ = Task.Run(async () =>
        {
            await _backend.OpenStreamAsync(id, stream, frame =>
            {
                try
                {
                    using var fd = JsonDocument.Parse(frame);
                    Post(new { t = "frame", id, frame = fd.RootElement.Clone() });
                }
                catch (Exception ex) { Log.Warn("解析事件帧失败: " + ex.Message); }
                return Task.CompletedTask;
            });
            Post(new { t = "stream-closed", id });
        });
    }

    void HandleCloseStream(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        _backend.CloseStream(id);
    }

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

    void HandleSearch(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var query = root.GetProperty("query").GetString();
        var count = root.TryGetProperty("count", out var c) && c.ValueKind == JsonValueKind.Number ? Math.Clamp(c.GetInt32(), 1, 20) : 8;
        var provider = root.TryGetProperty("provider", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : "duckduckgo";
        var apiKey = root.TryGetProperty("apiKey", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
        var cx = root.TryGetProperty("cx", out var cxEl) && cxEl.ValueKind == JsonValueKind.String ? cxEl.GetString() : null;
        _ = Task.Run(async () =>
        {
            try
            {
                var items = await WebSearch.SearchAsync(query, count, provider, apiKey, cx);
                PostRaw("{\"t\":\"search\",\"id\":" + JsonSerializer.Serialize(id) + ",\"items\":" + items + "}");
            }
            catch (Exception ex)
            {
                Log.Warn("搜索失败: " + ex.Message);
                Post(new { t = "search", id, items = "[]", error = ex.Message });
            }
        });
    }

    void HandleKbList(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var groupId = root.GetProperty("groupId").GetString();
        PostRaw("{\"t\":\"kb-list\",\"id\":" + JsonSerializer.Serialize(id) + ",\"items\":" + _kb.ListDocuments(groupId) + "}");
    }

    void HandleKbUpload(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var groupId = root.GetProperty("groupId").GetString();
        var name = root.GetProperty("name").GetString();
        var content = root.GetProperty("content").GetString();
        _ = Task.Run(async () =>
        {
            try
            {
                var saved = await _kb.AddDocumentAsync(groupId, name, content);
                Post(new { t = "kb-upload", id, ok = true, name = saved });
            }
            catch (Exception ex)
            {
                Log.Warn("知识库上传失败: " + ex.Message);
                Post(new { t = "kb-upload", id, ok = false, error = ex.Message });
            }
        });
    }

    void HandleKbDelete(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var groupId = root.GetProperty("groupId").GetString();
        var name = root.GetProperty("name").GetString();
        _kb.DeleteDocument(groupId, name);
        Post(new { t = "kb-delete", id, ok = true });
    }

    void HandleKbSearch(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var groupId = root.GetProperty("groupId").GetString();
        var query = root.GetProperty("query").GetString();
        var topK = root.TryGetProperty("topK", out var k) && k.ValueKind == JsonValueKind.Number ? Math.Clamp(k.GetInt32(), 1, 20) : 5;
        _ = Task.Run(async () =>
        {
            try
            {
                var items = await _kb.SearchAsync(groupId, query, topK);
                PostRaw("{\"t\":\"kb-search\",\"id\":" + JsonSerializer.Serialize(id) + ",\"items\":" + items + "}");
            }
            catch (Exception ex)
            {
                Log.Warn("知识库检索失败: " + ex.Message);
                Post(new { t = "kb-search", id, items = "[]", error = ex.Message });
            }
        });
    }

    void HandleGithubTest(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var mirrors = ReadStringArray(root, "mirrors");
        _ = Task.Run(async () =>
        {
            try
            {
                var items = await GitHubMirror.TestAsync(mirrors);
                PostRaw("{\"t\":\"github-test\",\"id\":" + JsonSerializer.Serialize(id) + ",\"items\":" + items + "}");
            }
            catch (Exception ex)
            {
                Log.Warn("GitHub 加速源测速失败: " + ex.Message);
                Post(new { t = "github-test", id, items = "[]", error = ex.Message });
            }
        });
    }

    void HandleOllamaStatus(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        _ = Task.Run(async () =>
        {
            try
            {
                var models = await _ollama.ListModelsAsync();
                Post(new { t = "ollama-status", id, installed = _ollama.Installed, running = _ollama.Running, models });
            }
            catch (Exception ex)
            {
                Log.Warn("Ollama 状态查询失败: " + ex.Message);
                Post(new { t = "ollama-status", id, installed = _ollama.Installed, running = _ollama.Running, models = "[]", error = ex.Message });
            }
        });
    }

    void HandleOllamaInstall(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var threads = root.TryGetProperty("threads", out var th) && th.ValueKind == JsonValueKind.Number
            ? Math.Clamp(th.GetInt32(), 1, 16) : 4;
        var mirrors = ReadStringArray(root, "mirrors");
        _ = Task.Run(async () =>
        {
            try
            {
                var url = await _ollama.GetDownloadUrlAsync();
                var urls = GitHubMirror.Build(url, mirrors);
                var task = _downloads.Start("Ollama 便携版", urls, _ollama.ZipPath, threads, () => _ollama.ExtractOllama(_ollama.ZipPath));
                Post(new { t = "ollama-result", id, ok = true, msg = "已加入下载队列", taskId = task.Id });
            }
            catch (Exception ex)
            {
                Log.Error("Ollama 安装任务创建失败", ex);
                Post(new { t = "ollama-result", id, ok = false, msg = ex.Message });
            }
        });
    }

    void HandleOllamaStart(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        _ = Task.Run(async () =>
        {
            try
            {
                await _ollama.StartAsync();
                Post(new { t = "ollama-result", id, ok = true, msg = "已启动" });
            }
            catch (Exception ex)
            {
                Log.Error("Ollama 启动失败", ex);
                Post(new { t = "ollama-result", id, ok = false, msg = ex.Message });
            }
        });
    }

    void HandleOllamaPull(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var name = root.GetProperty("name").GetString();
        _ = Task.Run(async () =>
        {
            try
            {
                await _ollama.PullAsync(name, line =>
                {
                    Post(new { t = "ollama-progress", id, msg = line });
                    return Task.CompletedTask;
                });
                Post(new { t = "ollama-result", id, ok = true, msg = "下载完成" });
            }
            catch (Exception ex)
            {
                Log.Error("Ollama 模型拉取失败 name=" + name, ex);
                Post(new { t = "ollama-result", id, ok = false, msg = ex.Message });
            }
        });
    }

    void HandleDlList(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        PostRaw("{\"t\":\"dl-list\",\"id\":" + JsonSerializer.Serialize(id) + ",\"tasks\":" + _downloads.List() + "}");
    }

    void HandleSkillSearch(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var query = root.TryGetProperty("query", out var q) && q.ValueKind == JsonValueKind.String ? q.GetString() : "";
        _ = Task.Run(async () =>
        {
            try
            {
                var items = await _market.SearchAsync(query);
                PostRaw("{\"t\":\"skill-search\",\"id\":" + JsonSerializer.Serialize(id) + ",\"items\":" + items + "}");
            }
            catch (Exception ex)
            {
                Log.Warn("技能搜索失败: " + ex.Message);
                Post(new { t = "skill-search", id, items = "[]", error = ex.Message });
            }
        });
    }

    void HandleSkillInstall(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var fullName = root.GetProperty("fullName").GetString();
        var branch = root.TryGetProperty("branch", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : "main";
        var mirrors = ReadStringArray(root, "mirrors");
        _ = Task.Run(async () =>
        {
            try
            {
                var name = await _market.InstallAsync(fullName, branch, mirrors);
                Post(new { t = "skill-install", id, ok = true, name, dir = _market.SkillsDir });
            }
            catch (Exception ex)
            {
                Log.Error("技能安装失败 " + fullName, ex);
                Post(new { t = "skill-install", id, ok = false, error = ex.Message });
            }
        });
    }

    void HandleMcpSearch(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var query = root.TryGetProperty("query", out var q) && q.ValueKind == JsonValueKind.String ? q.GetString() : "";
        _ = Task.Run(async () =>
        {
            try
            {
                var items = await _market.SearchAsync(query, "mcp");
                PostRaw("{\"t\":\"mcp-search\",\"id\":" + JsonSerializer.Serialize(id) + ",\"items\":" + items + "}");
            }
            catch (Exception ex)
            {
                Log.Warn("MCP 搜索失败: " + ex.Message);
                Post(new { t = "mcp-search", id, items = "[]", error = ex.Message });
            }
        });
    }

    void HandleMcpInstall(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var fullName = root.GetProperty("fullName").GetString();
        var branch = root.TryGetProperty("branch", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : "main";
        var mirrors = ReadStringArray(root, "mirrors");
        _ = Task.Run(async () =>
        {
            try
            {
                var dir = await _market.InstallMcpAsync(fullName, branch, mirrors);
                Post(new { t = "mcp-install", id, ok = true, dir });
            }
            catch (Exception ex)
            {
                Log.Error("MCP 下载失败 " + fullName, ex);
                Post(new { t = "mcp-install", id, ok = false, error = ex.Message });
            }
        });
    }

    void HandleProviderSave(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var providerId = root.GetProperty("providerId").GetString();
        var displayName = root.TryGetProperty("displayName", out var dn) && dn.ValueKind == JsonValueKind.String ? dn.GetString() : providerId;
        var api = root.TryGetProperty("api", out var ap) && ap.ValueKind == JsonValueKind.String ? ap.GetString() : "openai-completions";
        var baseURL = root.TryGetProperty("baseURL", out var bu) && bu.ValueKind == JsonValueKind.String ? bu.GetString() : null;
        var apiKey = root.TryGetProperty("apiKey", out var ak) && ak.ValueKind == JsonValueKind.String ? ak.GetString() : null;
        var models = root.TryGetProperty("models", out var mo) && mo.ValueKind == JsonValueKind.Array ? mo.Clone() : default;

        _ = Task.Run(async () =>
        {
            try
            {
                string credRef = null;
                if (!string.IsNullOrWhiteSpace(apiKey))
                {
                    credRef = "dsh-gui-" + providerId;
                    await _backend.RpcAsync("credentials.set",
                        JsonSerializer.SerializeToElement(new { @ref = credRef, value = apiKey }));
                }

                // 读 llm-pi-ai 当前 revision（乐观锁）
                long revision = 0;
                try
                {
                    var desc = await _backend.RpcAsync("settings.describe", default);
                    using var dd = JsonDocument.Parse(desc);
                    foreach (var n in dd.RootElement.GetProperty("value").GetProperty("namespaces").EnumerateArray())
                    {
                        if (n.GetProperty("ns").GetString() == "llm-pi-ai")
                        {
                            revision = n.TryGetProperty("revision", out var rv) ? rv.GetInt64() : 0;
                            break;
                        }
                    }
                }
                catch (Exception ex) { Log.Warn("读取 llm-pi-ai revision 失败: " + ex.Message); }

                var provider = new Dictionary<string, object>
                {
                    { "displayName", displayName },
                    { "api", api },
                };
                if (!string.IsNullOrWhiteSpace(baseURL)) provider["baseURL"] = baseURL;
                if (credRef != null) provider["apiKeyEnv"] = credRef;
                if (models.ValueKind == JsonValueKind.Array && models.GetArrayLength() > 0) provider["models"] = models;

                var patch = JsonSerializer.SerializeToElement(new
                {
                    providers = new Dictionary<string, object> { { providerId, provider } }
                });

                await _backend.RpcAsync("settings.update",
                    JsonSerializer.SerializeToElement(new { ns = "llm-pi-ai", patch, expectedRevision = revision }));

                Log.Info("供应商已配置: " + providerId);
                Post(new { t = "provider-save", id, ok = true, providerId });
            }
            catch (Exception ex)
            {
                Log.Error("配置供应商失败 " + providerId, ex);
                Post(new { t = "provider-save", id, ok = false, error = ex.Message });
            }
        });
    }

    void HandleProviderDiscover(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        _ = Task.Run(async () =>
        {
            try
            {
                var result = await _backend.RpcAsync("llm.discoverModels",
                    JsonSerializer.SerializeToElement(new { settingsNs = "llm-pi-ai" }));
                PostRaw("{\"t\":\"provider-discover\",\"id\":" + JsonSerializer.Serialize(id) + ",\"result\":" + result + "}");
            }
            catch (Exception ex)
            {
                Log.Warn("发现模型失败: " + ex.Message);
                Post(new { t = "provider-discover", id, ok = false, error = ex.Message });
            }
        });
    }

    internal void Post(object message)
    {
        string json;
        try { json = JsonSerializer.Serialize(message); }
        catch (Exception ex)
        {
            Log.Warn("序列化回推消息失败: " + ex.Message);
            return;
        }
        PostRaw(json);
    }

    void PostRaw(string json)
    {
        _ui.Post(_ =>
        {
            try { _wv.CoreWebView2?.PostWebMessageAsJson(json); }
            catch (Exception ex) { Log.Warn("回推 Web 消息失败: " + ex.Message); }
        }, null);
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

    // ---------- 文档抽取 / DPAPI 加解密 / 数据备份 ----------

    void HandleFileExtract(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var name = root.GetProperty("name").GetString();
        var data = root.GetProperty("data").GetString();
        _ = Task.Run(() =>
        {
            try
            {
                var bytes = Convert.FromBase64String(data ?? "");
                var text = DocumentParser.ExtractText(name, bytes);
                if (text == null)
                    Post(new { t = "file-extract", id, ok = false, text = "", error = "不支持的文件格式" });
                else
                    Post(new { t = "file-extract", id, ok = true, text });
            }
            catch (Exception ex)
            {
                Log.Warn("附件文字提取失败 name=" + name + ": " + ex.Message);
                Post(new { t = "file-extract", id, ok = false, text = "", error = ex.Message });
            }
        });
    }

    void HandleSecretEncrypt(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var value = root.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        try
        {
            var enc = ProtectedData.Protect(Encoding.UTF8.GetBytes(value ?? ""), null, DataProtectionScope.CurrentUser);
            Post(new { t = "secret-encrypt", id, ok = true, value = Convert.ToBase64String(enc) });
        }
        catch (Exception ex)
        {
            Log.Warn("DPAPI 加密失败: " + ex.Message);
            Post(new { t = "secret-encrypt", id, ok = false, error = ex.Message });
        }
    }

    void HandleSecretDecrypt(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var value = root.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        try
        {
            var dec = ProtectedData.Unprotect(Convert.FromBase64String(value ?? ""), null, DataProtectionScope.CurrentUser);
            Post(new { t = "secret-decrypt", id, ok = true, value = Encoding.UTF8.GetString(dec) });
        }
        catch (Exception ex)
        {
            Log.Warn("DPAPI 解密失败: " + ex.Message);
            Post(new { t = "secret-decrypt", id, ok = false, error = ex.Message });
        }
    }

    void HandleBackupExport(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var kbRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh", "knowledge");
        _ = Task.Run(() =>
        {
            try
            {
                var knowledge = new Dictionary<string, object>();
                if (Directory.Exists(kbRoot))
                {
                    foreach (var dir in Directory.GetDirectories(kbRoot))
                    {
                        var gid = Path.GetFileName(dir);
                        var docs = new List<object>();
                        foreach (var f in Directory.GetFiles(dir))
                        {
                            if (Path.GetFileName(f) == "index.json") continue;
                            try { docs.Add(new { name = Path.GetFileName(f), content = File.ReadAllText(f, Encoding.UTF8) }); } catch { }
                        }
                        if (docs.Count > 0) knowledge[gid] = docs;
                    }
                }
                Post(new { t = "backup-export", id, ok = true, knowledge });
            }
            catch (Exception ex)
            {
                Log.Error("备份导出失败", ex);
                Post(new { t = "backup-export", id, ok = false, error = ex.Message });
            }
        });
    }

    void HandleBackupImport(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var knowledge = root.TryGetProperty("knowledge", out var k) && k.ValueKind == JsonValueKind.Object ? k.Clone() : default;
        _ = Task.Run(() =>
        {
            try
            {
                var kbRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh", "knowledge");
                Directory.CreateDirectory(kbRoot);
                int count = 0;
                if (knowledge.ValueKind == JsonValueKind.Object)
                {
                    foreach (var g in knowledge.EnumerateObject())
                    {
                        var dir = Path.Combine(kbRoot, SanitizeFileName(g.Name));
                        Directory.CreateDirectory(dir);
                        if (g.Value.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var d in g.Value.EnumerateArray())
                            {
                                var name = d.TryGetProperty("name", out var n) ? n.GetString() : null;
                                var content = d.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : "";
                                if (string.IsNullOrWhiteSpace(name)) continue;
                                File.WriteAllText(Path.Combine(dir, SanitizeFileName(name)), content ?? "", Encoding.UTF8);
                                count++;
                            }
                        }
                    }
                }
                // 删除索引，强制下次检索时从文件重建（导入文档先按关键词检索，向量可后续重新上传生成）
                foreach (var dir in Directory.GetDirectories(kbRoot))
                {
                    try { var idx = Path.Combine(dir, "index.json"); if (File.Exists(idx)) File.Delete(idx); } catch { }
                }
                Post(new { t = "backup-import", id, ok = true, count });
            }
            catch (Exception ex)
            {
                Log.Error("备份导入失败", ex);
                Post(new { t = "backup-import", id, ok = false, error = ex.Message });
            }
        });
    }

    static string SanitizeFileName(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Trim();
    }

    /// <summary>从前端消息里读一个字符串数组字段（如加速源列表），缺失/非数组时返回空数组。</summary>
    static string[] ReadStringArray(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Array)
        {
            var list = new List<string>();
            foreach (var it in el.EnumerateArray())
                if (it.ValueKind == JsonValueKind.String) list.Add(it.GetString());
            return list.ToArray();
        }
        return Array.Empty<string>();
    }
}
