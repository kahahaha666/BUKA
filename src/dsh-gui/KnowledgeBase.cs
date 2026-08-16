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
/// 按分组隔离的本地知识库：文档存储 + 检索。
/// 检索为「向量语义 + 关键词」混合：Ollama 已启动且有 embedding 模型时用向量余弦相似度，
/// 否则自动回退纯关键词（BM25 式包含打分）。无外部硬依赖，向量能力按需启用。
/// 存储目录：~/.dsh/knowledge/&lt;groupId&gt;/，支持 txt / md / markdown。
/// </summary>
class KnowledgeBase
{
    readonly string _root;
    readonly OllamaManager _ollama;

    public KnowledgeBase(OllamaManager ollama)
    {
        _root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh", "knowledge");
        _ollama = ollama;
        try { Directory.CreateDirectory(_root); } catch { }
    }

    string DirFor(string groupId) => Path.Combine(_root, Sanitize(groupId));
    string IndexFor(string groupId) => Path.Combine(DirFor(groupId), "index.json");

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

        var idx = LoadIndex(groupId);
        idx.Docs.RemoveAll(d => d.Name == safe);
        var doc = new IndexDoc { Name = safe };

        // 先按文本块存全部 chunk（关键词检索始终可用），再对前若干块尽力向量化。
        var chunks = Chunk(content ?? "", 600, 150).Select(c => new IndexChunk { Text = c.Trim(), Vec = null }).ToList();
        doc.Chunks = chunks;

        if (_ollama != null && _ollama.Running)
        {
            try
            {
                idx.Model = await _ollama.PickEmbeddingModelAsync();
                int maxVec = Math.Min(chunks.Count, 300);   // 最多向量化 300 块，避免大文档卡死
                for (int i = 0; i < maxVec; i++)
                {
                    var vec = await _ollama.EmbedAsync(chunks[i].Text);
                    if (vec.Length > 0) chunks[i].Vec = vec;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("知识库向量化失败（回退关键词检索）: " + ex.Message);
                foreach (var c in chunks) c.Vec = null;
            }
        }

        idx.Docs.Add(doc);
        SaveIndex(groupId, idx);
        return safe;
    }

    public void DeleteDocument(string groupId, string name)
    {
        var safe = Sanitize(name);
        var path = Path.Combine(DirFor(groupId), safe);
        if (File.Exists(path)) File.Delete(path);
        var idx = LoadIndex(groupId);
        idx.Docs.RemoveAll(d => d.Name == safe);
        SaveIndex(groupId, idx);
    }

    /// <summary>检索相关片段，返回 [{doc, snippet, score}]。向量可用则混合，否则纯关键词。</summary>
    public async Task<string> SearchAsync(string groupId, string query, int topK = 5)
    {
        var idx = GetOrBuildIndex(groupId);
        if (idx.Docs.Count == 0) return "[]";

        float[] qvec = null;
        if (_ollama != null && _ollama.Running)
        {
            try { qvec = await _ollama.EmbedAsync(query); }
            catch { qvec = null; }
        }

        var qterms = Tokenize(query);
        var results = new List<(double score, string doc, string snippet)>();
        foreach (var d in idx.Docs)
        {
            foreach (var ch in d.Chunks)
            {
                if (string.IsNullOrWhiteSpace(ch.Text)) continue;
                double score = 0;
                if (qvec != null && ch.Vec != null && ch.Vec.Length == qvec.Length)
                    score += (Cosine(qvec, ch.Vec) + 1) * 5.0;   // 向量分 0~10
                if (qterms.Length > 0)
                    score += Score(qterms, ch.Text);               // 关键词分
                if (score > 0) results.Add((score, d.Name, ch.Text.Trim()));
            }
        }

        var top = results.OrderByDescending(r => r.score).Take(topK)
            .Select(r => new { doc = r.doc, snippet = Truncate(r.snippet, 800), score = Math.Round(r.score, 2) });
        return JsonSerializer.Serialize(top);
    }

    // ---------- 索引读写 ----------

    IndexFile LoadIndex(string groupId)
    {
        try
        {
            if (File.Exists(IndexFor(groupId)))
                return JsonSerializer.Deserialize<IndexFile>(File.ReadAllText(IndexFor(groupId), Encoding.UTF8)) ?? new IndexFile();
        }
        catch (Exception ex) { Log.Warn("读取知识库索引失败: " + ex.Message); }
        return new IndexFile();
    }

    void SaveIndex(string groupId, IndexFile idx)
    {
        try { File.WriteAllText(IndexFor(groupId), JsonSerializer.Serialize(idx), Encoding.UTF8); }
        catch (Exception ex) { Log.Warn("写入知识库索引失败: " + ex.Message); }
    }

    /// <summary>拿索引；索引缺失但目录有文档时，现场用文件文本构建「仅文本」索引（兼容旧数据）。</summary>
    IndexFile GetOrBuildIndex(string groupId)
    {
        var idx = LoadIndex(groupId);
        var dir = DirFor(groupId);
        if (idx.Docs.Count == 0 && Directory.Exists(dir))
        {
            foreach (var f in Directory.GetFiles(dir).Where(IsSupported))
            {
                string text;
                try { text = File.ReadAllText(f, Encoding.UTF8); } catch { continue; }
                var doc = new IndexDoc { Name = Path.GetFileName(f) };
                foreach (var ch in Chunk(text, 600, 150))
                    doc.Chunks.Add(new IndexChunk { Text = ch.Trim(), Vec = null });
                idx.Docs.Add(doc);
            }
        }
        return idx;
    }

    // ---------- 工具 ----------

    static double Cosine(float[] a, float[] b)
    {
        double dot = 0, na = 0, nb = 0;
        for (int i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        if (na == 0 || nb == 0) return 0;
        return dot / (Math.Sqrt(na) * Math.Sqrt(nb));
    }

    static bool IsSupported(string f) =>
        f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
        f.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
        f.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase) ||
        f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ||
        f.EndsWith(".docx", StringComparison.OrdinalIgnoreCase);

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

class IndexDoc
{
    public string Name { get; set; }
    public List<IndexChunk> Chunks { get; set; } = new List<IndexChunk>();
}

class IndexChunk
{
    public string Text { get; set; }
    public float[] Vec { get; set; }
}

class IndexFile
{
    public string Model { get; set; }
    public List<IndexDoc> Docs { get; set; } = new List<IndexDoc>();
}
