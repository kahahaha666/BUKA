using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace DshGui;

/// <summary>
/// 多引擎网络搜索。返回 JSON 数组 [{title,url,snippet}]。
///
/// 免 key（抓网页 HTML，可能随页面结构/反爬变化而失效）：
///   duckduckgo / bing-web / baidu / sogou
/// 需 API key（走官方 JSON 接口，稳定）：
///   bing（Bing Web Search） / google（Custom Search，需额外 cx） / brave / tavily / serper
/// </summary>
static class WebSearch
{
    public static async Task<string> SearchAsync(string query, int count, string provider, string apiKey, string cx)
    {
        switch ((provider ?? "").ToLowerInvariant())
        {
            case "bing": return await SearchBingApiAsync(query, count, apiKey);
            case "google": return await SearchGoogleAsync(query, count, apiKey, cx);
            case "brave": return await SearchBraveAsync(query, count, apiKey);
            case "tavily": return await SearchTavilyAsync(query, count, apiKey);
            case "serper": return await SearchSerperAsync(query, count, apiKey);
            case "bing-web": return await SearchBingWebAsync(query, count);
            case "baidu": return await SearchBaiduAsync(query, count);
            case "sogou": return await SearchSogouAsync(query, count);
            default: return await SearchDuckDuckGoAsync(query, count);
        }
    }

    // ---------- 免 key：DuckDuckGo HTML ----------

    static async Task<string> SearchDuckDuckGoAsync(string query, int count)
    {
        using var hc = MakeClient();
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

    // ---------- 免 key：Bing 网页版 HTML ----------

    static async Task<string> SearchBingWebAsync(string query, int count)
    {
        using var hc = MakeClient();
        hc.DefaultRequestHeaders.Referrer = new Uri("https://www.bing.com/");
        var url = "https://www.bing.com/search?q=" + Uri.EscapeDataString(query) + "&setlang=zh-hans&count=" + count;
        var html = await hc.GetStringAsync(url);
        return JsonSerializer.Serialize(ParseBingWeb(html, count));
    }

    static List<object> ParseBingWeb(string html, int count)
    {
        var list = new List<object>();
        // 每个结果包裹在 <li class="b_algo"> 里
        foreach (Match li in Regex.Matches(html, "<li class=\"b_algo\"[^>]*>(.*?)</li>", RegexOptions.Singleline))
        {
            if (list.Count >= count) break;
            var block = li.Groups[1].Value;
            var a = Regex.Match(block, "<a[^>]+href=\"([^\"]+)\"[^>]*>(.*?)</a>", RegexOptions.Singleline);
            if (!a.Success) continue;
            var url = WebUtility.HtmlDecode(a.Groups[1].Value);
            var title = StripHtml(a.Groups[2].Value);
            var snippet = StripHtml(ExtractSnippet(block, "b_caption", "p"));
            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(title)) continue;
            list.Add(new { title, url, snippet });
        }
        return list;
    }

    // ---------- 免 key：百度 HTML ----------

    static async Task<string> SearchBaiduAsync(string query, int count)
    {
        using var hc = MakeClient();
        hc.DefaultRequestHeaders.Referrer = new Uri("https://www.baidu.com/");
        var url = "https://www.baidu.com/s?wd=" + Uri.EscapeDataString(query) + "&rn=" + count;
        var html = await hc.GetStringAsync(url);
        return JsonSerializer.Serialize(ParseBaidu(html, count));
    }

    static List<object> ParseBaidu(string html, int count)
    {
        var list = new List<object>();
        // 结果块：<div class="result c-container ..."> ... </div>（含 mu 属性记真实域名）
        foreach (Match m in Regex.Matches(html, "<div[^>]*class=\"[^\"]*result[^\"]*c-container[^\"]*\"[^>]*>(.*?)</div>\\s*</div>", RegexOptions.Singleline))
        {
            if (list.Count >= count) break;
            var block = m.Groups[1].Value;
            var a = Regex.Match(block, "<a[^>]+href=\"([^\"]+)\"[^>]*>(.*?)</a>", RegexOptions.Singleline);
            if (!a.Success) continue;
            var url = WebUtility.HtmlDecode(a.Groups[1].Value);
            var title = StripHtml(a.Groups[2].Value);
            var snippet = StripHtml(ExtractSnippet(block, "c-abstract", null) + ExtractSnippet(block, "content-right_", null));
            if (string.IsNullOrWhiteSpace(title)) continue;
            list.Add(new { title, url, snippet });
        }
        return list;
    }

    // ---------- 免 key：搜狗 HTML ----------

    static async Task<string> SearchSogouAsync(string query, int count)
    {
        using var hc = MakeClient();
        hc.DefaultRequestHeaders.Referrer = new Uri("https://www.sogou.com/");
        var url = "https://www.sogou.com/web?query=" + Uri.EscapeDataString(query);
        var html = await hc.GetStringAsync(url);
        return JsonSerializer.Serialize(ParseSogou(html, count));
    }

    static List<object> ParseSogou(string html, int count)
    {
        var list = new List<object>();
        // 结果块：<div class="vrwrap"> 或 <div class="rb">
        foreach (Match m in Regex.Matches(html, "<div[^>]*class=\"(?:vrwrap|rb)\"[^>]*>(.*?)</div>\\s*</div>", RegexOptions.Singleline))
        {
            if (list.Count >= count) break;
            var block = m.Groups[1].Value;
            var a = Regex.Match(block, "<a[^>]+href=\"([^\"]+)\"[^>]*>(.*?)</a>", RegexOptions.Singleline);
            if (!a.Success) continue;
            var url = WebUtility.HtmlDecode(a.Groups[1].Value);
            var title = StripHtml(a.Groups[2].Value);
            var snippet = StripHtml(ExtractSnippet(block, "str_info", null) + ExtractSnippet(block, "text-layout", null));
            if (string.IsNullOrWhiteSpace(title)) continue;
            list.Add(new { title, url, snippet });
        }
        return list;
    }

    // ---------- 需 key：Bing Web Search API ----------

    static async Task<string> SearchBingApiAsync(string query, int count, string apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) throw new Exception("Bing 需要 API Key");
        using var hc = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        hc.DefaultRequestHeaders.Add("Ocp-Apim-Subscription-Key", apiKey);
        var url = "https://api.bing.microsoft.com/v7.0/search?q=" + Uri.EscapeDataString(query) + "&count=" + count + "&mkt=zh-CN";
        var json = await hc.GetStringAsync(url);
        using var doc = JsonDocument.Parse(json);
        var list = new List<object>();
        if (doc.RootElement.TryGetProperty("webPages", out var wp) && wp.TryGetProperty("value", out var arr))
        {
            foreach (var it in arr.EnumerateArray())
                list.Add(Result(it, "name", "url", "snippet"));
        }
        return JsonSerializer.Serialize(list);
    }

    // ---------- 需 key：Google Custom Search ----------

    static async Task<string> SearchGoogleAsync(string query, int count, string apiKey, string cx)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) throw new Exception("Google 需要 API Key");
        if (string.IsNullOrWhiteSpace(cx)) throw new Exception("Google 需要搜索引擎 ID（cx）");
        using var hc = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        var url = "https://www.googleapis.com/customsearch/v1?key=" + Uri.EscapeDataString(apiKey)
            + "&cx=" + Uri.EscapeDataString(cx) + "&q=" + Uri.EscapeDataString(query) + "&num=" + count;
        var json = await hc.GetStringAsync(url);
        using var doc = JsonDocument.Parse(json);
        var list = new List<object>();
        if (doc.RootElement.TryGetProperty("items", out var arr))
        {
            foreach (var it in arr.EnumerateArray())
                list.Add(Result(it, "title", "link", "snippet"));
        }
        return JsonSerializer.Serialize(list);
    }

    // ---------- 需 key：Brave Search API ----------

    static async Task<string> SearchBraveAsync(string query, int count, string apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) throw new Exception("Brave 需要 API Key");
        using var hc = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        hc.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        hc.DefaultRequestHeaders.Add("X-Subscription-Token", apiKey);
        var url = "https://api.search.brave.com/res/v1/web/search?q=" + Uri.EscapeDataString(query) + "&count=" + count;
        var json = await hc.GetStringAsync(url);
        using var doc = JsonDocument.Parse(json);
        var list = new List<object>();
        if (doc.RootElement.TryGetProperty("web", out var web) && web.TryGetProperty("results", out var arr))
        {
            foreach (var it in arr.EnumerateArray())
                list.Add(Result(it, "title", "url", "description"));
        }
        return JsonSerializer.Serialize(list);
    }

    // ---------- 需 key：Tavily ----------

    static async Task<string> SearchTavilyAsync(string query, int count, string apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) throw new Exception("Tavily 需要 API Key");
        using var hc = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        var body = JsonSerializer.Serialize(new { api_key = apiKey, query, max_results = count, search_depth = "basic" });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var resp = await hc.PostAsync("https://api.tavily.com/search", content);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var list = new List<object>();
        if (doc.RootElement.TryGetProperty("results", out var arr))
        {
            foreach (var it in arr.EnumerateArray())
                list.Add(Result(it, "title", "url", "content"));
        }
        return JsonSerializer.Serialize(list);
    }

    // ---------- 需 key：Serper.dev ----------

    static async Task<string> SearchSerperAsync(string query, int count, string apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) throw new Exception("Serper 需要 API Key");
        using var hc = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        hc.DefaultRequestHeaders.Add("X-API-KEY", apiKey);
        var body = JsonSerializer.Serialize(new { q = query, gl = "cn", hl = "zh-cn", num = count });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var resp = await hc.PostAsync("https://google.serper.dev/search", content);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var list = new List<object>();
        if (doc.RootElement.TryGetProperty("organic", out var arr))
        {
            foreach (var it in arr.EnumerateArray())
                list.Add(Result(it, "title", "link", "snippet"));
        }
        return JsonSerializer.Serialize(list);
    }

    // ---------- 通用辅助 ----------

    static HttpClient MakeClient()
    {
        var hc = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        hc.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");
        hc.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");
        hc.DefaultRequestHeaders.AcceptLanguage.ParseAdd("zh-CN,zh;q=0.9,en;q=0.8");
        return hc;
    }

    /// <summary>从 JSON 对象里取三个字段，缺字段填空串。</summary>
    static object Result(JsonElement it, string t, string u, string s) => new
    {
        title = it.TryGetProperty(t, out var te) && te.ValueKind == JsonValueKind.String ? te.GetString() : "",
        url = it.TryGetProperty(u, out var ue) && ue.ValueKind == JsonValueKind.String ? ue.GetString() : "",
        snippet = it.TryGetProperty(s, out var se) && se.ValueKind == JsonValueKind.String ? se.GetString() : "",
    };

    /// <summary>从 HTML 块里提取指定 class 容器内的第一个 <p>（或整块）文本。className 为空则取整块。</summary>
    static string ExtractSnippet(string block, string className, string innerTag)
    {
        string src = block;
        if (!string.IsNullOrEmpty(className))
        {
            var m = Regex.Match(block, "class=\"[^\"]*" + Regex.Escape(className) + "[^\"]*\"[^>]*>(.*?)</(?:div|span|p)>", RegexOptions.Singleline);
            if (!m.Success) return "";
            src = m.Groups[1].Value;
        }
        if (!string.IsNullOrEmpty(innerTag))
        {
            var p = Regex.Match(src, "<" + innerTag + "[^>]*>(.*?)</" + innerTag + ">", RegexOptions.Singleline);
            if (p.Success) src = p.Groups[1].Value;
        }
        return src;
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

    static string StripHtml(string s) => Regex.Replace(s ?? "", "<[^>]+>", "")
        .Replace("&amp;", "&").Replace("&lt;", "<").Replace("&gt;", ">")
        .Replace("&nbsp;", " ").Replace("&quot;", "\"").Trim();
}
