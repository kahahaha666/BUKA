using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace DshGui;

/// <summary>
/// 轻量网络搜索：默认走 DuckDuckGo HTML（免 key），也可切 Bing API（需在设置里填 key）。
/// 返回 JSON 数组 [{title,url,snippet}]，默认 5~10 条。
/// </summary>
static class WebSearch
{
    public static async Task<string> SearchAsync(string query, int count, string provider, string apiKey)
    {
        if (provider == "bing" && !string.IsNullOrWhiteSpace(apiKey))
            return await SearchBingAsync(query, count, apiKey);
        return await SearchDuckDuckGoAsync(query, count);
    }

    static async Task<string> SearchDuckDuckGoAsync(string query, int count)
    {
        using var hc = new HttpClient();
        hc.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");
        var url = "https://html.duckduckgo.com/html/?q=" + Uri.EscapeDataString(query);
        var html = await hc.GetStringAsync(url);
        return JsonSerializer.Serialize(ParseDuckDuckGo(html, count));
    }

    static List<object> ParseDuckDuckGo(string html, int count)
    {
        var list = new List<object>();
        var links = Regex.Matches(html, "class=\"result__a\"[^>]*href=\"([^\"]+)\"[^>]*>(.*?)</a>", RegexOptions.Singleline);
        var snippets = Regex.Matches(html, "class=\"result__snippet\"[^>]*>(.*?)</(?:a|div)>", RegexOptions.Singleline);
        for (int i = 0; i < links.Count && list.Count < count; i++)
        {
            var url = CleanUrl(links[i].Groups[1].Value);
            var title = StripHtml(links[i].Groups[2].Value);
            var snippet = i < snippets.Count ? StripHtml(snippets[i].Groups[1].Value) : "";
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(title)) continue;
            list.Add(new { title, url, snippet });
        }
        return list;
    }

    static string CleanUrl(string raw)
    {
        raw = WebUtility.HtmlDecode(raw ?? "").Trim();
        var idx = raw.IndexOf("uddg=", StringComparison.Ordinal);
        if (idx >= 0)
        {
            var v = raw.Substring(idx + 5);
            var amp = v.IndexOf('&');
            if (amp >= 0) v = v.Substring(0, amp);
            try { v = WebUtility.UrlDecode(v); } catch { }
            if (v.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return v;
        }
        if (raw.StartsWith("//")) return "https:" + raw;
        return raw;
    }

    static string StripHtml(string s) => Regex.Replace(s ?? "", "<[^>]+>", "").Replace("&amp;", "&").Replace("&lt;", "<").Replace("&gt;", ">").Trim();

    static async Task<string> SearchBingAsync(string query, int count, string apiKey)
    {
        using var hc = new HttpClient();
        hc.DefaultRequestHeaders.Add("Ocp-Apim-Subscription-Key", apiKey);
        var url = "https://api.bing.microsoft.com/v7.0/search?q=" + Uri.EscapeDataString(query) + "&count=" + count + "&mkt=zh-CN";
        var json = await hc.GetStringAsync(url);
        using var doc = JsonDocument.Parse(json);
        var list = new List<object>();
        if (doc.RootElement.TryGetProperty("webPages", out var wp) && wp.TryGetProperty("value", out var arr))
        {
            foreach (var it in arr.EnumerateArray())
            {
                list.Add(new
                {
                    title = it.TryGetProperty("name", out var t) ? t.GetString() : "",
                    url = it.TryGetProperty("url", out var u) ? u.GetString() : "",
                    snippet = it.TryGetProperty("snippet", out var s) ? s.GetString() : "",
                });
            }
        }
        return JsonSerializer.Serialize(list);
    }
}