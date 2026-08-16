using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace DshGui;

/// <summary>网络搜索 / GitHub 加速测速 / 知识库 / 文档抽取 / DPAPI 加解密 / 备份 / 魔搭下载。</summary>
partial class MessageRouter
{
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

    void HandleMsDownload(JsonElement root)
    {
        var id = root.GetProperty("id").GetString();
        var modelId = (root.GetProperty("modelId").GetString() ?? "").Trim().Trim('/');
        var fileName = (root.GetProperty("fileName").GetString() ?? "").Trim();
        var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString().Trim() : null;
        var threads = root.TryGetProperty("threads", out var th) && th.ValueKind == JsonValueKind.Number
            ? Math.Clamp(th.GetInt32(), 1, 16) : 4;
        if (string.IsNullOrWhiteSpace(modelId) || string.IsNullOrWhiteSpace(fileName))
        {
            Post(new { t = "ms-download", id, ok = false, msg = "请填写魔搭模型路径和 GGUF 文件名" });
            return;
        }
        if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(fileName);
        _ = Task.Run(() =>
        {
            try
            {
                var url = "https://www.modelscope.cn/models/" + modelId + "/resolve/master/" + fileName;
                var dest = Path.Combine(_ollama.GgufDir, SanitizeFileName(fileName));
                Directory.CreateDirectory(_ollama.GgufDir);
                var task = _downloads.Start("魔搭模型 " + name, new[] { url }, dest, threads, () =>
                {
                    // 下载完成后导入内置 Ollama（同步回调里阻塞等待异步 create 完成）
                    _ollama.CreateFromGgufAsync(dest, name).GetAwaiter().GetResult();
                });
                Post(new { t = "ms-download", id, ok = true, msg = "已加入下载队列", taskId = task.Id });
            }
            catch (Exception ex)
            {
                Log.Error("魔搭下载任务创建失败", ex);
                Post(new { t = "ms-download", id, ok = false, msg = ex.Message });
            }
        });
    }
}
