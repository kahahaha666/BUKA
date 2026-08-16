using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DshGui;

/// <summary>
/// Spawns a dedicated `dsh web` backend and exposes a generic RPC proxy plus
/// WebSocket event-stream relay. All HTTP/WS happens here in the .NET process,
/// so the WebView2 page (file://) never hits the harness's browser-trust fence.
/// </summary>
class HarnessBackend : IDisposable
{
    Process _proc;
    HttpClient _http;
    int _port;
    string _baseUrl;
    readonly CancellationTokenSource _cts = new CancellationTokenSource();
    readonly object _lock = new object();
    readonly Dictionary<string, ClientWebSocket> _sockets = new Dictionary<string, ClientWebSocket>();

    public int Port => _port;
    public bool Ready { get; private set; }
    public string Error { get; private set; }

    static string ResolveNode()
    {
        // 优先用打包内的便携 node（自包含，零依赖）
        var bundled = Path.Combine(AppContext.BaseDirectory, "node", "node.exe");
        if (File.Exists(bundled)) return bundled;
        // 回退到系统安装的 node
        foreach (var pf in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        })
        {
            if (pf == null) continue;
            var p = Path.Combine(pf, "nodejs", "node.exe");
            if (File.Exists(p)) return p;
        }
        return "node";
    }

    static string ResolveDshBin()
    {
        // 优先用打包内的 harness（自包含，零依赖）
        var bundled = Path.Combine(AppContext.BaseDirectory, "dsh", "lib", "bin.js");
        if (File.Exists(bundled)) return bundled;
        // 回退到 npm 全局安装的 harness
        var npm = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm");
        var bin = Path.Combine(npm, "node_modules", "@deepseek-ai", "dsh", "lib", "bin.js");
        return File.Exists(bin) ? bin : null;
    }

    static int FindFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    public async Task StartAsync()
    {
        var node = ResolveNode();
        var bin = ResolveDshBin();
        if (bin == null)
        {
            Error = "找不到 BUKA 后端（%APPDATA%\\npm\\node_modules\\@deepseek-ai\\dsh）";
            Log.Error(Error);
            return;
        }

        _port = FindFreePort();
        _baseUrl = "http://127.0.0.1:" + _port;

        var psi = new ProcessStartInfo
        {
            FileName = node,
            Arguments = "\"" + bin + "\" web --port " + _port,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };

        try
        {
            _proc = Process.Start(psi);
        }
        catch (Exception ex)
        {
            Error = "启动 dsh web 失败: " + ex.Message;
            Log.Error(Error, ex);
            return;
        }

        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };

        // 异步排空子进程输出：避免缓冲区写满阻塞 node，并把输出落盘成日志。
        _ = Task.Run(() => DrainOutputAsync(_proc));

        // Poll until the web server answers (fallback owner may take a few
        // seconds to register while the harness boots).
        var deadline = DateTime.UtcNow.AddSeconds(45);
        while (DateTime.UtcNow < deadline)
        {
            if (_proc.HasExited)
            {
                Error = "dsh web 提前退出（exit code " + _proc.ExitCode + "）";
                Log.Error(Error);
                return;
            }
            try
            {
                using var resp = await _http.GetAsync(_baseUrl + "/", _cts.Token);
                if ((int)resp.StatusCode < 500)
                {
                    Ready = true;
                    Log.Info("dsh web 已就绪, port=" + _port);
                    return;
                }
            }
            catch
            {
                // not ready yet
            }
            await Task.Delay(300, _cts.Token);
        }
        Error = "dsh web 启动超时";
        Log.Error(Error);
    }

    /// <summary>并发排空子进程的 stdout/stderr，避免缓冲写满阻塞进程，并写入日志。</summary>
    static async Task DrainOutputAsync(Process proc)
    {
        try
        {
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(stdout))
                Log.Info("dsh web stdout: " + stdout.Trim());
            if (!string.IsNullOrWhiteSpace(stderr))
                Log.Warn("dsh web stderr: " + stderr.Trim());
        }
        catch (Exception ex)
        {
            Log.Warn("读取 dsh web 输出失败: " + ex.Message);
        }
    }

    void EnsureReady()
    {
        if (!Ready || _http == null)
            throw new Exception("后端尚未就绪" + (Error != null ? "：" + Error : ""));
    }

    /// <summary>POST a unary RPC; returns the server-response `result` object as raw JSON.</summary>
    public async Task<string> RpcAsync(string method, JsonElement payload)
    {
        EnsureReady();
        var envelope = new Dictionary<string, object>
        {
            ["type"] = "client-request",
            ["rpcId"] = Guid.NewGuid().ToString(),
            ["method"] = method,
            ["payload"] = payload.ValueKind == JsonValueKind.Undefined ? (object)new { } : payload,
        };
        var body = JsonSerializer.Serialize(envelope);
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var resp = await _http.PostAsync(_baseUrl + "/api/" + method, content, _cts.Token);
        if (!resp.IsSuccessStatusCode)
            throw new Exception("HTTP " + (int)resp.StatusCode + " for " + method);
        var text = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.GetProperty("result").GetRawText();
    }

    /// <summary>Answer a server-request (approval / question) via POST /api/respond.</summary>
    public async Task RespondAsync(string rpcId, JsonElement value)
    {
        EnsureReady();
        var body = JsonSerializer.Serialize(new
        {
            type = "client-response",
            rpcId = rpcId,
            result = new { ok = true, value = value.ValueKind == JsonValueKind.Undefined ? (object)new { } : value },
        });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var resp = await _http.PostAsync(_baseUrl + "/api/respond", content, _cts.Token);
        // receipt is advisory; failures surface as stream/error frames on the host side
        _ = await resp.Content.ReadAsStringAsync();
    }

    /// <summary>Open an event stream and pump each JSON frame to <paramref name="onFrame"/>.</summary>
    public async Task OpenStreamAsync(string id, string stream, Func<string, Task> onFrame)
    {
        EnsureReady();
        var ws = new ClientWebSocket();
        lock (_lock)
        {
            if (_sockets.TryGetValue(id, out var old) && old != ws)
            {
                try { old.Abort(); old.Dispose(); } catch { }
                Log.Warn("重复打开事件流 id=" + id + "，已关闭旧连接");
            }
            _sockets[id] = ws;
        }
        try
        {
            await ws.ConnectAsync(new Uri("ws://127.0.0.1:" + _port + "/api/events." + stream), _cts.Token);
            var buf = new byte[64 * 1024];
            var sb = new StringBuilder();
            while (ws.State == WebSocketState.Open)
            {
                sb.Clear();
                WebSocketReceiveResult res;
                do
                {
                    res = await ws.ReceiveAsync(new ArraySegment<byte>(buf), _cts.Token);
                    if (res.MessageType == WebSocketMessageType.Close) break;
                    sb.Append(Encoding.UTF8.GetString(buf, 0, res.Count));
                } while (!res.EndOfMessage);

                if (res.MessageType == WebSocketMessageType.Close) break;
                var text = sb.ToString();
                if (!string.IsNullOrWhiteSpace(text)) await onFrame(text);
            }
        }
        catch (OperationCanceledException) { /* 主动取消，属正常流程 */ }
        catch (Exception ex)
        {
            Log.Warn("WebSocket 事件流中断 id=" + id + ": " + ex.Message);
        }
        finally
        {
            lock (_lock) _sockets.Remove(id);
            try { ws.Dispose(); } catch { }
        }
    }

    public void CloseStream(string id)
    {
        lock (_lock)
        {
            if (_sockets.TryGetValue(id, out var ws))
            {
                try { ws.Abort(); } catch { }
                _sockets.Remove(id);
            }
        }
    }

    public void Dispose()
    {
        Log.Info("释放 HarnessBackend");
        try { _cts.Cancel(); } catch { }
        lock (_lock)
        {
            foreach (var ws in _sockets.Values)
            {
                try { ws.Abort(); } catch { }
                try { ws.Dispose(); } catch { }
            }
            _sockets.Clear();
        }
        try { _http?.Dispose(); } catch { }
        try
        {
            if (_proc != null && !_proc.HasExited)
                _proc.Kill(entireProcessTree: true);
        }
        catch { }
        try { _proc?.Dispose(); } catch { }
    }
}
