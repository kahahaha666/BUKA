using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace DshGui;

/// <summary>One concurrent download task: mirrors + breakpoint resume + pause/resume/cancel + speed.</summary>
class DownloadTask : IDisposable
{
    const int CHUNK_BYTES = 4 * 1024 * 1024;

    public string Id;
    public string Name;
    public string[] Mirrors;
    public string Dest;
    public int Threads = 4;
    public Action AfterDownload;   // optional post step (e.g. extract)

    public volatile string Status = "pending";   // pending/downloading/paused/extracting/done/error/cancelled
    public long Total, Done;
    public double Speed;
    public string Mirror = "";
    public string Error = "";
    public Action Changed;

    /// <summary>进入终态的时间，供 DownloadManager 清理过期任务。</summary>
    public DateTime FinishedAt;

    CancellationTokenSource _cts;
    volatile bool _paused;
    long _lastSampleBytes;
    DateTime _lastSampleTime = DateTime.UtcNow;

    public int Percent => Total > 0 ? (int)(Done * 100 / Total) : 0;

    public void Pause() { _paused = true; _lastSampleTime = DateTime.UtcNow; _lastSampleBytes = Done; Changed?.Invoke(); }
    public void Resume() { _paused = false; _lastSampleTime = DateTime.UtcNow; _lastSampleBytes = Done; Changed?.Invoke(); }
    public void Cancel()
    {
        Status = "cancelled";
        try { _cts?.Cancel(); } catch { }
        Log.Info("下载已取消: " + Name);
        Changed?.Invoke();
    }

    public void Dispose()
    {
        try { _cts?.Dispose(); } catch { }
    }

    public string Snapshot() => JsonSerializer.Serialize(new
    {
        id = Id, name = Name, status = Status, total = Total, done = Done,
        speed = (long)Speed, percent = Percent, mirror = Mirror, error = Error,
    });

    public async Task RunAsync()
    {
        _cts = new CancellationTokenSource();
        try
        {
            await RunCoreAsync();
        }
        finally
        {
            if (Status == "done" || Status == "error" || Status == "cancelled")
                FinishedAt = DateTime.UtcNow;
            try { _cts.Dispose(); } catch { }
        }
    }

    async Task RunCoreAsync()
    {
        Status = "downloading";
        string tmp = Dest + ".part";

        long total = 0;
        foreach (var m in Mirrors)
        {
            try { total = await GetSizeAsync(m); if (total > 0) break; } catch { }
        }
        if (total <= 0)
        {
            Status = "error"; Error = "无法获取文件大小";
            Log.Error("下载失败（无法获取文件大小）: " + Name);
            Changed?.Invoke(); return;
        }
        Total = total;

        try
        {
            using (var fs = new FileStream(tmp, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                fs.SetLength(total);
        }
        catch (Exception ex)
        {
            Status = "error"; Error = "无法写入临时文件";
            Log.Error("下载失败（无法写入临时文件）: " + Name, ex);
            Changed?.Invoke(); return;
        }

        var chunks = new List<(long s, long e)>();
        for (long p = 0; p < total; p += CHUNK_BYTES)
            chunks.Add((p, Math.Min(p + CHUNK_BYTES - 1, total - 1)));
        var doneMap = new bool[chunks.Count];
        Done = 0;

        var reportTask = ReportLoopAsync();
        bool ok = false;
        for (int mi = 0; mi < Mirrors.Length; mi++)
        {
            if (_cts.IsCancellationRequested) break;
            if (mi > 0) Log.Warn("切换下载镜像: " + Mirrors[mi]);
            Mirror = Mirrors[mi];
            try
            {
                ok = await DownloadChunksAsync(Mirror, tmp, chunks, doneMap);
                if (ok) break;
            }
            catch (Exception ex) { Log.Warn("镜像下载失败: " + Mirror + " -> " + ex.Message); }
        }
        try { _cts.Cancel(); } catch { }
        try { await reportTask; } catch { }

        if (ok)
        {
            try { if (File.Exists(tmp)) File.Move(tmp, Dest, true); } catch (Exception ex) { Log.Warn("重命名临时文件失败: " + ex.Message); }
            try
            {
                Status = "extracting";
                Changed?.Invoke();
                AfterDownload?.Invoke();
            }
            catch (Exception ex)
            {
                Status = "error"; Error = ex.Message;
                Log.Error("下载后处理失败: " + Name, ex);
                Changed?.Invoke(); return;
            }
            Status = "done";
            Log.Info("下载完成: " + Name);
        }
        else if (_paused)
        {
            Status = "paused";
        }
        else if (Status != "cancelled")
        {
            Status = "error"; Error = "下载失败（所有镜像均不可用）";
            Log.Error("下载失败（所有镜像均不可用）: " + Name);
        }
        Changed?.Invoke();
    }

    async Task<long> GetSizeAsync(string url)
    {
        using var hc = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Range = new RangeHeaderValue(0, 0);
        using var resp = await hc.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        if (resp.StatusCode == System.Net.HttpStatusCode.PartialContent)
            return resp.Content.Headers.ContentRange?.Length ?? 0;
        if (resp.StatusCode == System.Net.HttpStatusCode.OK)
            return resp.Content.Headers.ContentLength ?? 0;
        return 0;
    }

    async Task<bool> DownloadChunksAsync(string mirror, string tmp, List<(long s, long e)> chunks, bool[] doneMap)
    {
        using var hc = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        int next = 0;
        var failed = new int[1];
        var workers = new List<Task>();
        for (int t = 0; t < Math.Max(1, Threads); t++)
        {
            workers.Add(Task.Run(async () =>
            {
                while (true)
                {
                    while (_paused && !_cts.IsCancellationRequested) await Task.Delay(100);
                    if (_cts.IsCancellationRequested || failed[0] != 0) return;
                    int idx = Interlocked.Increment(ref next) - 1;
                    if (idx >= chunks.Count) return;
                    if (doneMap[idx]) continue;
                    var (s, e) = chunks[idx];
                    try
                    {
                        await DownloadRangeAsync(hc, mirror, tmp, s, e);
                        if (_cts.IsCancellationRequested) return;
                        doneMap[idx] = true;
                        Interlocked.Add(ref Done, e - s + 1);
                    }
                    catch
                    {
                        if (_cts.IsCancellationRequested) return;
                        Interlocked.Exchange(ref failed[0], 1);
                        return;
                    }
                }
            }));
        }
        await Task.WhenAll(workers);
        return failed[0] == 0 && !_cts.IsCancellationRequested;
    }

    async Task DownloadRangeAsync(HttpClient hc, string url, string tmp, long start, long end)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Range = new RangeHeaderValue(start, end);
        using var resp = await hc.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();
        using var src = await resp.Content.ReadAsStreamAsync();
        using var fs = new FileStream(tmp, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        fs.Seek(start, SeekOrigin.Begin);
        var buf = new byte[256 * 1024];
        long remaining = end - start + 1;
        while (remaining > 0)
        {
            while (_paused && !_cts.IsCancellationRequested) await Task.Delay(100);
            if (_cts.IsCancellationRequested) return;
            int n = await src.ReadAsync(buf, 0, (int)Math.Min(buf.Length, remaining));
            if (n == 0) break;
            await fs.WriteAsync(buf, 0, n);
            remaining -= n;
            Interlocked.Add(ref Done, n);
        }
    }

    async Task ReportLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                if (!_paused) Status = "downloading";
                else Status = "paused";
                var now = DateTime.UtcNow;
                var elapsed = (now - _lastSampleTime).TotalSeconds;
                if (elapsed > 0.3)
                {
                    Speed = (Done - _lastSampleBytes) / elapsed;
                    _lastSampleBytes = Done;
                    _lastSampleTime = now;
                }
                Changed?.Invoke();
                await Task.Delay(400);
            }
        }
        catch { }
    }
}

/// <summary>Manages multiple concurrent download tasks and broadcasts updates.</summary>
class DownloadManager
{
    const int MaxFinishedTasks = 50;   // 终态任务保留上限，超出则清理最旧的

    readonly Dictionary<string, DownloadTask> _tasks = new();
    public Action<string> OnUpdate;   // task snapshot JSON

    public DownloadTask Start(string name, string[] mirrors, string dest, int threads, Action afterDownload = null)
    {
        var task = new DownloadTask
        {
            Id = Guid.NewGuid().ToString("N").Substring(0, 8),
            Name = name,
            Mirrors = mirrors,
            Dest = dest,
            Threads = threads,
            AfterDownload = afterDownload,
        };
        lock (_tasks)
        {
            PruneFinishedLocked();
            _tasks[task.Id] = task;
        }
        task.Changed = () => OnUpdate?.Invoke(task.Snapshot());
        Log.Info("加入下载任务: " + name + " (id=" + task.Id + ")");
        _ = task.RunAsync();
        OnUpdate?.Invoke(task.Snapshot());
        return task;
    }

    public void Pause(string id) { lock (_tasks) { if (_tasks.TryGetValue(id, out var t)) t.Pause(); } }
    public void Resume(string id) { lock (_tasks) { if (_tasks.TryGetValue(id, out var t)) t.Resume(); } }
    public void Cancel(string id) { lock (_tasks) { if (_tasks.TryGetValue(id, out var t)) t.Cancel(); } }

    public string List()
    {
        var arr = new List<JsonElement>();
        lock (_tasks)
        {
            PruneFinishedLocked();
            foreach (var t in _tasks.Values)
                arr.Add(JsonSerializer.Deserialize<JsonElement>(t.Snapshot()));
        }
        return JsonSerializer.Serialize(arr);
    }

    /// <summary>清理超出保留上限的终态任务，避免任务字典无限增长（调用方需持有 _tasks 锁）。</summary>
    void PruneFinishedLocked()
    {
        var finished = new List<DownloadTask>();
        foreach (var t in _tasks.Values)
            if (t.Status == "done" || t.Status == "error" || t.Status == "cancelled")
                finished.Add(t);
        if (finished.Count <= MaxFinishedTasks) return;

        finished.Sort((a, b) => a.FinishedAt.CompareTo(b.FinishedAt));
        var excess = finished.Count - MaxFinishedTasks;
        for (int i = 0; i < excess; i++)
        {
            _tasks.Remove(finished[i].Id);
            finished[i].Dispose();
        }
    }
}
