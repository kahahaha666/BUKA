# DeepSeek Harness GUI（dsh-gui）交接文档

> 给下一个接续开发 Agent 的说明。读完即可无缝继续。
> 最近一次更新：完成「知识库向量语义检索 + 9 引擎搜索 + GitHub 加速 + 搜索/知识库移入设置」之后。

## 一、项目是什么

一个 Codex 风格的 **DeepSeek Harness 桌面客户端**（液态玻璃 UI）。把命令行里的
`@deepseek-ai/dsh` 包成带图形界面的桌面程序：C# 自己 spawn 一个 `dsh web`，做 RPC 代理 +
WebSocket 事件流，前端用 WebView2 的 postMessage 与 C# 通信。

技术栈：.NET 8 WinForms 无边框 + WebView2（Edge 内核）；前端纯 vanilla HTML/CSS/JS（无框架无构建）。

## 二、文件结构（当前）

```
E:\BUKA\
├── src\dsh-gui\
│   ├── Program.cs          入口 + 窗口装配（薄壳，~177 行）
│   ├── MessageRouter.cs    消息路由 + OCR/更新/版本/供应商/搜索/知识库/加速（~700 行，偏大）
│   ├── NativeMethods.cs    P/Invoke + 窗口常量
│   ├── Log.cs              文件日志（%LocalAppData%\dsh-gui\logs\，按天滚动）
│   ├── HarnessBackend.cs   spawn dsh web + RPC 代理 + WS 事件流 + stdout/stderr 排空
│   ├── OllamaManager.cs    内置 Ollama（端口 11435，独立目录；含 EmbedAsync/PickEmbeddingModelAsync）
│   ├── DownloadManager.cs  多任务下载（多镜像/断点续传/暂停/清理）
│   ├── SkillMarket.cs      skill/MCP 市场（GitHub 搜索/下载/安装，走 GitHubMirror 加速）
│   ├── GitHubMirror.cs     GitHub 加速统一模块（Build 候选列表 + TestAsync 测速）
│   ├── WebSearch.cs        9 引擎网络搜索（免 key 抓取 + 需 key API）
│   ├── KnowledgeBase.cs    本地知识库（向量语义 + 关键词兜底，索引存 index.json）
│   ├── DocumentParser.cs   PDF（UglyToad.PdfPig）/ docx 文本提取
│   ├── dsh-gui.csproj      TFM=net8.0-windows10.0.19041.0，发布 index.html/styles.css/app.js
│   └── ui\ index.html(结构) + styles.css + app.js(~1630 行)
├── scripts\  build.ps1 / make_icon.ps1
├── docs\     HANDOFF.md（本文件）/ LEGACY-HANDOFF.md（已过时，仅供考古）
└── dist\     发布产物（桌面快捷方式指向这里）
```

## 三、已完成功能清单

- 后端接通：spawn + RPC 代理 + WS 事件流 + 真 streaming + 工具卡片 + 审批/问题应答（液态玻璃卡片，审批有「允许/拒绝」，不再自动放行）
- 会话：多标签页 + 历史 + 自动压缩 shadow 处理 + 上下文用量条
- **分组 project**：顶部分组栏，点「＋分组」输名字创建，每组多个对话（localStorage 存 `dsh-groups`）
- **模型供应商**：内置 37 家（见第四节）+ 自定义 OpenAI 格式/本地部署 + 自动获取模型 + 测试链接 + 每会话独立切换（`session.selectModel`，切换后上下文保留）
- **技能市场**：GitHub 搜索/下载/安装（`~/.dsh/skills/`）
- **MCP 市场**：GitHub 搜索/下载（`~/.dsh/mcp-servers/`，仅下载，未接入运行）
- **GitHub 加速**：设置→通用→GitHub 加速，可开关/多选预设/自定义源/测试；所有 GitHub 下载（Ollama/技能/MCP）走多镜像 fallback（`GitHubMirror.cs`）
- **网络搜索**：9 引擎（免 key：DuckDuckGo / Bing 网页版 / 百度 / 搜狗；需 key：Bing / Google / Brave / Tavily / Serper），key 按引擎 DPAPI 加密存 localStorage，Google 额外 cx 字段；结果可「发送到会话」
- **本地知识库**：按分组隔离（`~/.dsh/knowledge/<groupId>/`），支持 txt/md/PDF/Word，Ollama embedding 向量语义 + 关键词兜底，对话自动注入片段（RAG）；支持拖拽上传 + 试搜预览 + 发送到会话
- **附件抽文字**：对话附件拖入 PDF/Word/txt 自动提取文字注入上下文（`DocumentParser.cs`）
- **数据备份**：设置→通用→数据备份，导出/导入（localStorage + 知识库打包 JSON）
- 内置 OCR（Windows.Media.Ocr）、内置 Ollama（下载/启动/拉模型/embedding）、多任务下载管理器
- 界面：搜索/知识库从左侧导航移入设置（新增「搜索」「知识库」两个 tab），左侧只剩 对话/历史/技能/MCP/设置
- 窗口：无边框拖动缩放、置顶钉、双击最大化、自定义背景（含按比例裁切）
- 规范化：命名空间 DshGui、Log 日志、DownloadTask IDisposable + 任务清理、XSS 修复（safeUrl）

## 四、dsh 关键 API（重要，已探测确认，勿重摸）

dsh 版本 0.1.0-rc.6，**cordis 插件系统**，配置走 YAML patch。RPC 信封四象限：

```
ClientRequest {type:'client-request', rpcId, method, payload} → POST /api/<method>
响应 {type:'server-response', rpcId, result:{ok, value|error}}
HTTP 状态码只表达传输层；业务错误一律 200 + result.ok=false
```

关键方法（前端 `rpc(method, payload)`，C# 走 `HarnessBackend.RpcAsync`）：

| 方法 | payload | 说明 |
|---|---|---|
| `llm.providers` | {} | 返回 37 家供应商 `{providers:[{provider,displayName,settingsNs,settingsPath,active,declared}]}` |
| `llm.models` | {} | 返回 `{groups:[{id,name,models:[{id,name,reasoning}]}]}`（仅 active 供应商有模型） |
| `llm.discoverModels` | {settingsNs:"llm-pi-ai"} | 发现模型（需 provider 已配置 baseURL，否则报 model-discovery-failed） |
| `session.models` | {sessionId} | 当前会话可用模型分组 |
| `session.selectModel` | {sessionId, provider, model, reasoningEffort} | 切换会话模型（上下文保留） |
| `settings.describe` | {} | 返回 `{value:{namespaces:[{ns,schema,value,revision,secrets}]}}` |
| `settings.update` | {ns, patch, expectedRevision} | 乐观锁更新配置 |
| `credentials.set` | {ref, value} | 存 API Key（ref 为引用名，value 为 key） |
| `credentials.describe` | {refs:[]} | 查凭证 |
| `skill.list` | {sessionId} | 会话级技能列表 |
| `session.list/create/prompt/history/rename/fork/cancel` | — | 会话管理 |
| `agentPreset.list` | {} | 工作方式预设 |

### 供应商配置（重点）

所有供应商统一通过 `settings.update` 写入 namespace `llm-pi-ai`，path `providers.<id>`：

```json
settings.update({
  ns: "llm-pi-ai",
  patch: { providers: { "<id>": {
    displayName: "显示名",
    api: "openai-completions",   // 三选一：openai-completions / openai-responses / anthropic-messages
    baseURL: "http://localhost:11434/v1",  // 自定义端点（OpenAI 格式/本地 Ollama/LM Studio/vLLM）
    apiKeyEnv: "<credential-ref>",  // 引用 credentials.set 的 ref 或环境变量名
    models: [{ id:"m", name:"M" }]   // 可选，留空则靠 discoverModels 自动发现
  }}}
})
```

- `api` 只有 3 个取值：`openai-completions`（OpenAI 格式，接 Ollama/LM Studio/vLLM）、`openai-responses`、`anthropic-messages`
- API Key 流程：`credentials.set({ref:"dsh-gui-<id>", value:"sk-..."})` 存 key → 配置里 `apiKeyEnv:"dsh-gui-<id>"` 引用

### 内置 37 家供应商

deepseek-official、openai、anthropic、google、google-vertex、mistral、groq、cerebras、together、xai、nvidia、amazon-bedrock、azure-openai-responses、fireworks、github-copilot、openrouter、huggingface、cloudflare-ai-gateway、cloudflare-workers-ai、vercel-ai-gateway、opencode、opencode-go、kimi-coding、moonshotai、moonshotai-cn、minimax、minimax-cn、qwen-token-plan(/-cn/-sgp)、zai、zai-coding-cn、ant-ling、xiaomi、xiaomi-token-plan(-ams/-cn/-sgp) 等。

### MCP（重要结论）

`@deepseek-ai/dsh-mcp-client`（0.0.1-rc.1）**没有 `dsh.bundle` 声明**，无法作为 profile 插件加载。
即 **dsh 0.1.0-rc.6 的 MCP 功能不成熟，一键配置做不了**。MCP 下载已实现（存 `~/.dsh/mcp-servers/`），
等 dsh 后续版本补上 bundle 声明后，用 `dsh plugin --profile web add <包名>` 安装 + `settings.update` 配置即可。

### 其他

- skill 目录：`~/.dsh/skills/`（SkillMarket.cs 里 `_skillsDir` 常量，若 harness 识别不到改这里）
- dsh CLI：`dsh web --port <port>`、`dsh --profile web --dump-config`（导出配置）、`dsh plugin --profile web add <pkg>`（需 pnpm，已装 11.21）
- profile 目录：`~/.dsh/profiles/`；web profile 默认只有 DeepSeek 官方，其余供应商靠 `llm-pi-ai` 动态配置

## 五、待办事项（用户需求，尚未做完）

按优先级：

1. **MCP 一键配置并启动**（受 dsh 版本限制，见第四节，等 dsh 更新）
2. **背景折射效果**（当前是毛玻璃 blur，用户要苹果式透明折射；真·全透明需窗口级 Per-Pixel Alpha，纯 CSS 做不到）
3. **去掉左侧小图标**（index.html sidebar 的 nav-item 里 svg，用户要求去掉）
4. **本地 3-4B OCR 模型 + 魔搭 ModelScope 联动下载**（当前是 Windows.Media.Ocr 系统 OCR；Ollama 视觉 OCR 需手动下 vision 模型）
5. **知识库进阶**：更智能的分块/排序（当前已支持 txt/md/PDF/Word + 向量/关键词检索，但分块固定 600 字、按余弦+关键词融合，可再优化）
6. **权限细粒度**（当前只有 只读/工作区可写/全允许 三档，缺"仅该目录"）
7. **致谢补全**（设置页已有"致谢与出处"，但未逐项注明借用出处链接）

## 六、构建 / 运行 / 调试

```powershell
# 一键构建发布到 dist\
.\scripts\build.ps1
# 或手动
dotnet publish src\dsh-gui\dsh-gui.csproj -c Release -r win-x64 --self-contained false -o dist
```

- 运行：双击 `dist\dsh-gui.exe`（桌面已有快捷方式「DeepSeek Harness GUI」）
- 前端 JS 语法检查：`node -e "new Function(require('fs').readFileSync('src/dsh-gui/ui/app.js','utf8'))"`
- 调试截图：`dsh-gui.exe --screenshot path.png`（3.5s 后抓 WebView2）
- 日志：`%LocalAppData%\dsh-gui\logs\dsh-gui-YYYYMMDD.log`

## 七、关键坑

1. WebView2 收前端消息用 `WebMessageAsJson`，别用 `TryGetWebMessageAsString`（抛异常）
2. `JsonElement` 生命周期：`using(JsonDocument)` 释放前必须 `.Clone()`
3. `file://` 页面 Origin="null" 会被 harness 信任围栏拦，必须走 C# 代理
4. `-webkit-app-region: drag` 在 WebView2 不可靠，窗口拖动用 `ReleaseCapture+SendMessage(WM_NCLBUTTONDOWN)`
5. OCR 需 TFM net8.0-windows10.0.19041.0（已配好）
6. 内置 Ollama 用端口 11435 + 独立 OLLAMA_MODELS，别碰 11434（用户自带的）
7. `ollama-status` 不要自动启动 Ollama
8. 下载断点续传按 4MB 块粒度，暂停时正在下的块会重下
9. 国内 GitHub 加速源（gh-proxy 系）会失效，全挂时去 设置→通用→GitHub 加速 里换源/加自定义源即可，无需改代码（统一走 `GitHubMirror.cs`）
10. GitHub 未认证搜索限速 10 次/分钟，命中 403 给友好提示
11. 构建有 1 个警告 MSB3277（WindowsBase 4.0/5.0 冲突，来自 WebView2 的 Wpf 引用，无害）
12. 两个 dsh web 实例共享 `~/.dsh` 会话存储（GUI 的和 agent 自己的），属预期
13. 免 key 搜索引擎（百度/搜狗/Bing 网页版）是抓 HTML 解析，反爬严、页面结构常变，失效时优先换 API 引擎或改 `WebSearch.cs` 对应解析规则
14. 知识库向量化依赖内置 Ollama 已启动且有 embedding 模型（nomic-embed-text / bge-m3），否则自动回退关键词检索；大文档最多向量化前 300 块，避免卡死
