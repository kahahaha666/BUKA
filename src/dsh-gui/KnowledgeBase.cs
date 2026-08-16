using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace DshGui;

/// <summary>
/// 按分组隔离的本地知识库（可用版）：文档存储 + 关键词检索，无外部依赖。
/// 存储目录：~/.dsh/knowledge/&lt;groupId&gt;/，支持 txt / md / markdown。
/// </summary>
class KnowledgeBase
{
    readonly string _root;

    public KnowledgeBase()
    {
        _root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh", "knowledge");
        try { Directory.CreateDirectory(_root); } catch { }
    }

    string DirFor(string groupId) => Path.Combine(_root, Sanitize(groupId));

    public string ListDocuments(string groupId)
    {
        var dir = DirFor(groupId);
        var list = new List<object>();
        if (Directory.Exists(dir))
        {
            foreach (var f in Directory.GetFiles(dir).Where(IsSupported))
            {
                var fi = new FileInfo(f);
                list.Add(new { name = fi.Name, size = fi.Length, modified = fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm") });
            }
        }
        return JsonSerializer.Serialize(list);
    }

    public async Task<string> AddDocumentAsync(string groupId, string name, string content)
    {
        var dir = DirFor(groupId);
        Directory.CreateDirectory(dir);
        var safe = Sanitize(name);
        if (string.IsNullOrEmpty(safe)) safe = "doc-" + DateTime.Now.Ticks + ".txt";
        var path = Path.Combine(dir, safe);
        await File.WriteAllTextAsync(path, content ?? "", Encoding.UTF8);
        return safe;
    }

    public void DeleteDocument(string groupId, string name)
    {
        var path = Path.Combine(DirFor(groupId), Sanitize(name));
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>检索相关片段，返回 [{doc, snippet, score}]。</summary>
    public string Search(string groupId, string query, int topK = 5)
    {
        var dir = DirFor(groupId);
        var results = new List<(double score, string doc, string snippet)>();
        if (!Directory.Exists(dir)) return "[]";
        var qterms = Tokenize(query);
        if (qterms.Length == 0) return "[]";

        foreach (var f in Directory.GetFiles(dir).Where(IsSupported))
        {
            string text;
            try { text = File.ReadAllText(f, Encoding.UTF8); } catch { continue; }
            foreach (var ch in Chunk(text, 600, 150))
            {
                var score = Score(qterms, ch);
                if (score > 0) results.Add((score, Path.GetFileName(f), ch.Trim()));
            }
        }

        var top = results.OrderByDescending(r => r.score).Take(topK)
            .Select(r => new { doc = r.doc, snippet = Truncate(r.snippet, 800), score = Math.Round(r.score, 2) });
        return JsonSerializer.Serialize(top);
    }

    static bool IsSupported(string f) =>
        f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
        f.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
        f.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase);

    static string Sanitize(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Trim();
    }

    static string[] Tokenize(string text)
    {
        var words = new List<string>();
        foreach (Match m in Regex.Matches(text ?? "", @"[\u4e00-\u9fa5]|[a-zA-Z0-9]+"))
        {
            var t = m.Value;
            if (Regex.IsMatch(t, @"^[\u4e00-\u9fa5]$")) words.Add(t);          // 单个汉字
            else if (t.Length >= 2) words.Add(t.ToLowerInvariant());            // 英文 / 数字词
        }
        return words.Distinct().ToArray();
    }

    static IEnumerable<string> Chunk(string text, int size, int overlap)
    {
        text = text ?? "";
        int step = Math.Max(1, size - overlap);
        for (int i = 0; i < text.Length; i += step)
        {
            var len = Math.Min(size, text.Length - i);
            if (len <= 0) break;
            yield return text.Substring(i, len);
        }
    }

    static double Score(string[] qterms, string chunk)
    {
        var lower = chunk.ToLowerInvariant();
        double score = 0;
        foreach (var t in qterms)
        {
            var tt = t.ToLowerInvariant();
            if (lower.Contains(tt)) score += tt.Length >= 2 ? 2.0 : 1.0;   // 词比单字权重高
        }
        return score;
    }

    static string Truncate(string s, int n) => s.Length <= n ? s : s.Substring(0, n) + "…";
}