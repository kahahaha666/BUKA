using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

namespace DshGui;

/// <summary>
/// 核心：前端消息路由 + 窗口控制 + RPC / 事件流代理。
/// 实例运行在 UI 线程，耗时操作一律切到 Task.Run，回推用 SynchronizationContext.Post。
/// 其余能力分散在 MessageRouter.Platform / Search / Ollama 三个 partial 文件。
/// </summary>
partial class MessageRouter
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
                case "ms-download": HandleMsDownload(root); return;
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

    static string SanitizeFileName(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Trim();
    }
}
