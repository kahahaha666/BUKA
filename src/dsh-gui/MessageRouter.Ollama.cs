using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

namespace DshGui;

/// <summary>内置 Ollama / 下载 / 技能 MCP 市场 / 模型供应商配置。</summary>
partial class MessageRouter
{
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
}
