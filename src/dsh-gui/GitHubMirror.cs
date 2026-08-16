using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace DshGui;

/// <summary>
/// 统一的 GitHub 加速镜像模块：把 GitHub 文件下载 URL 转成「加速源前缀 + 原 URL」的候选列表，
/// 下载器逐个 fallback。直连 URL 始终作为最后兜底，保证加速源全挂时仍可下载（慢但可用）。
/// 注意：加速只针对「文件下载」（release 安装包 / codeload 仓库 zip / raw 文件），
/// GitHub 的 API 元数据请求（搜索、release 列表）不需要也不应走这里。
/// </summary>
static class GitHubMirror
{
    /// <summary>把用户启用的前缀转成候选 URL 列表；空前缀数组则只返回直连。</summary>
    public static string[] Build(string url, IEnumerable<string> prefixes)
    {
        var list = new List<string>();
        if (prefixes != null)
        {
            foreach (var p in prefixes)
            {
                var prefix = Normalize(p);
                if (prefix.Length == 0) continue;
                list.Add(prefix + url);
            }
        }
        if (!list.Contains(url)) list.Add(url);   // 直连兜底
        return list.ToArray();
    }

    static string Normalize(string p)
    {
        p = (p ?? "").Trim();
        if (p.Length == 0) return "";
        if (!p.EndsWith("/")) p += "/";
        return p;
    }

    /// <summary>
    /// 测速：用固定小目标（github.com/favicon.ico）经各加速源请求，返回 JSON 数组
    /// [{prefix, ok, ms}]，供前端展示哪个源通、哪个快。
    /// </summary>
    public static async Task<string> TestAsync(IEnumerable<string> prefixes, int timeoutMs = 8000)
    {
        const string target = "https://github.com/favicon.ico";
        var results = new List<object>();
        foreach (var p in (prefixes ?? Array.Empty<string>()).Distinct())
        {
            var prefix = Normalize(p);
            if (prefix.Length == 0) continue;
            var url = prefix + target;
            var ok = false;
            var sw = Stopwatch.StartNew();
            try
            {
                using var hc = new HttpClient { Timeout = TimeSpan.FromMilliseconds(timeoutMs) };
                hc.DefaultRequestHeaders.UserAgent.ParseAdd("dsh-gui");
                using var resp = await hc.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                ok = resp.IsSuccessStatusCode;
            }
            catch { /* 超时 / 网络失败按不可用处理 */ }
            sw.Stop();
            results.Add(new { prefix, ok, ms = sw.ElapsedMilliseconds });
        }
        return JsonSerializer.Serialize(results);
    }
}
