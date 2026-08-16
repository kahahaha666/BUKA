using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace DshGui;

/// <summary>
/// 技能市场：接入 GitHub 社区，搜索 / 下载 / 安装 skill 到本地 harness 技能目录。
/// 搜索走 GitHub 官方 Search API（未认证限速约 10 次/分钟），下载走 codeload 仓库 zip。
/// skill 安装目录：~/.dsh/skills/（若 harness 的 skill 目录不同，改 SkillsDir 常量）。
/// </summary>
class SkillMarket : IDisposable
{
    readonly string _dshHome;
    readonly string _skillsDir;
    readonly string _mcpDir;
    readonly string _cacheDir;
    readonly HttpClient _http;

    public SkillMarket()
    {
        _dshHome = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh");
        _skillsDir = Path.Combine(_dshHome, "skills");
        _mcpDir = Path.Combine(_dshHome, "mcp-servers");
        _cacheDir = Path.Combine(_skillsDir, ".cache");
        try { Directory.CreateDirectory(_skillsDir); Directory.CreateDirectory(_mcpDir); Directory.CreateDirectory(_cacheDir); }
        catch (Exception ex) { Log.Warn("创建技能目录失败: " + ex.Message); }

        _http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("dsh-gui");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public string SkillsDir => _skillsDir;
    public string McpDir => _mcpDir;

    /// <summary>搜索 GitHub 上的仓库，返回 JSON 数组字符串。kind 为 skill 或 mcp。</summary>
    public async Task<string> SearchAsync(string query, string kind = "skill")
    {
        var suffix = kind == "mcp" ? "mcp server" : "skill";
        var kw = string.IsNullOrWhiteSpace(query) ? suffix : query.Trim() + " " + suffix;
        var q = Uri.EscapeDataString(kw + " in:name,description,readme");
        var url = "https://api.github.com/search/repositories?q=" + q + "&sort=stars&order=desc&per_page=24";

        using var resp = await _http.GetAsync(url);
        if ((int)resp.StatusCode == 403)
            throw new Exception("GitHub 搜索限流（未认证约 10 次/分钟），请稍等再试");
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var items = new List<object>();
        foreach (var it in doc.RootElement.GetProperty("items").EnumerateArray())
        {
            items.Add(new
            {
                fullName = it.GetProperty("full_name").GetString(),
                name = it.GetProperty("name").GetString(),
                description = it.GetProperty("description").ValueKind == JsonValueKind.String
                    ? it.GetProperty("description").GetString() : "",
                htmlUrl = it.GetProperty("html_url").GetString(),
                stars = it.GetProperty("stargazers_count").GetInt32(),
                branch = it.GetProperty("default_branch").GetString(),
                owner = it.GetProperty("owner").GetProperty("login").GetString(),
            });
        }
        return JsonSerializer.Serialize(items);
    }

    /// <summary>下载并安装一个 skill（full_name 形如 owner/repo），返回安装的 skill 名。</summary>
    public async Task<string> InstallAsync(string fullName, string branch, string[] mirrors)
    {
        if (string.IsNullOrWhiteSpace(branch)) branch = "main";

        var safe = fullName.Replace('/', '_');
        var zipPath = Path.Combine(_cacheDir, safe + ".zip");
        var extractDir = Path.Combine(_cacheDir, safe);

        await DownloadZipAsync(fullName, branch, zipPath, mirrors);

        if (Directory.Exists(extractDir)) { try { Directory.Delete(extractDir, true); } catch { } }
        ZipFile.ExtractToDirectory(zipPath, extractDir);

        var installed = InstallFrom(extractDir);

        try { File.Delete(zipPath); } catch { }
        try { Directory.Delete(extractDir, true); } catch { }

        if (installed.Count == 0)
            throw new Exception("该仓库未找到 SKILL.md，可能不是 skill 仓库");

        var names = string.Join(", ", installed);
        Log.Info("技能安装完成: " + names);
        return names;
    }

    /// <summary>下载并解压一个 MCP 服务器仓库到 ~/.dsh/mcp-servers/&lt;repo&gt;/，返回安装路径。</summary>
    public async Task<string> InstallMcpAsync(string fullName, string branch, string[] mirrors)
    {
        if (string.IsNullOrWhiteSpace(branch)) branch = "main";

        var safe = fullName.Replace('/', '_');
        var zipPath = Path.Combine(_cacheDir, safe + ".zip");
        var extractDir = Path.Combine(_cacheDir, safe);

        await DownloadZipAsync(fullName, branch, zipPath, mirrors);

        if (Directory.Exists(extractDir)) { try { Directory.Delete(extractDir, true); } catch { } }
        ZipFile.ExtractToDirectory(zipPath, extractDir);

        // codeload zip 解压后是一个 <repo>-<branch>/ 子目录
        var sub = Directory.GetDirectories(extractDir);
        var root = sub.Length == 1 ? sub[0] : extractDir;

        var repoName = fullName.Split('/').Last();
        var target = Path.Combine(_mcpDir, Sanitize(repoName));
        CopyDirectory(root, target);

        try { File.Delete(zipPath); } catch { }
        try { Directory.Delete(extractDir, true); } catch { }

        Log.Info("MCP 服务器已下载: " + target);
        return target;
    }

    async Task DownloadZipAsync(string fullName, string branch, string zipPath, string[] mirrors)
    {
        Exception last = null;
        foreach (var b in new[] { branch, "main", "master" }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct())
        {
            var baseUrl = "https://codeload.github.com/" + fullName + "/zip/refs/heads/" + b;
            foreach (var url in GitHubMirror.Build(baseUrl, mirrors))
            {
                try
                {
                    using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                    resp.EnsureSuccessStatusCode();
                    using (var fs = File.Create(zipPath))
                    using (var src = await resp.Content.ReadAsStreamAsync())
                        await src.CopyToAsync(fs);
                    return;
                }
                catch (Exception ex) { last = ex; }
            }
        }
        throw new Exception("下载仓库失败: " + (last?.Message ?? "未知错误"));
    }

    List<string> InstallFrom(string extractDir)
    {
        var installed = new List<string>();
        // codeload zip 解压后是一个 <repo>-<branch>/ 子目录
        var sub = Directory.GetDirectories(extractDir);
        var root = sub.Length == 1 ? sub[0] : extractDir;

        foreach (var md in Directory.GetFiles(root, "SKILL.md", SearchOption.AllDirectories))
        {
            var skillDir = Path.GetDirectoryName(md);
            var name = ReadSkillName(md) ?? new DirectoryInfo(skillDir).Name;
            var target = Path.Combine(_skillsDir, Sanitize(name));
            CopyDirectory(skillDir, target);
            installed.Add(name);
        }
        return installed;
    }

    static string ReadSkillName(string skillMdPath)
    {
        try
        {
            foreach (var line in File.ReadLines(skillMdPath).Take(20))
            {
                var t = line.Trim();
                if (t.StartsWith("name:", StringComparison.OrdinalIgnoreCase))
                {
                    var v = t.Substring(5).Trim().Trim('"', '\'');
                    if (v.Length > 0) return v;
                }
            }
        }
        catch { }
        return null;
    }

    static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim().Trim('.');
        return string.IsNullOrEmpty(name) ? "skill" : name;
    }

    static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src))
            File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(src))
            CopyDirectory(d, Path.Combine(dst, Path.GetFileName(d)));
    }

    public void Dispose()
    {
        try { _http.Dispose(); } catch { }
    }
}
