# BUKA - AI 编码助手

> 一个 Codex 风格的 **AI 编码桌面客户端**（液态玻璃 UI）。
> 将多种 AI 模型整合到一个能点的桌面应用，让 AI 编码 Agent 在这个界面里跑。

[![.NET](https://img.shields.io/badge/.NET-8-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Windows](https://img.shields.io/badge/Windows-10%2B-0078D6?logo=windows)](https://www.microsoft.com/windows)
[![License](https://img.shields.io/badge/License-MIT-2ea44f)](./LICENSE)

## 这是什么

BUKA 是一个 AI 编码助手桌面客户端。本项目将多种 AI 模型整合成带图形界面的桌面程序：

- **后端已接通**：程序自己 spawn 一个 `dsh web`，通过 C# 代理 RPC + WebSocket 事件流给前端，实现真 streaming、工具卡片、会话/技能/模型/预设全打通。
- **内置 OCR**：`Windows.Media.Ocr`（zh-Hans 优先），图片转文字，无需额外模型。
- **内置 Ollama**：独立目录 + 独立端口（`11435`），不影响用户自带的 Ollama。
- **多任务下载管理器**：多镜像 / 断点续传 / 暂停续传取消 / 速度 / 并发可调。

## 功能特性

- 会话：多标签页 + 历史（`session.list` / `session.history`，含自动压缩 shadow 处理）+ 分组 project
- 技能（`skill.list`）、工作方式预设（`agentPreset.list` → `session.create`）、模型选择器（按供应商分组，每会话独立）
- 网络搜索：9 个引擎（免 key：DuckDuckGo / Bing 网页版 / 百度 / 搜狗；需 API key：Bing / Google / Brave / Tavily / Serper），结果可一键「发送到会话」
- 本地知识库：按分组隔离，支持 txt/md/PDF/Word，Ollama embedding 向量语义检索 + 关键词兜底，对话自动注入相关片段（RAG）；支持拖拽上传 + 试搜预览
- 底部输入框：附件(+)/联网(地球)/深度思考(大脑)/OCR(扫描) + 模型下拉 + 发送；拖入 PDF/Word 自动抽文字注入上下文
- 深度思考（`reasoningEffort`）、权限（`settings.update`）；审批/选择题以液态玻璃卡片呈现（允许 / 拒绝）
- 上下文用量条 + 自动压缩卡片（查看 / 复制 / 下载精简内容）
- 内置 OCR、内置 Ollama（下载 / 启动 / 拉取模型 / embedding）
- 多任务下载管理器（弹窗查看任务列表）
- GitHub 加速：设置里配置加速源（多选 fallback），所有 GitHub 下载走加速
- 数据备份：一键导出 / 导入（会话 / 分组 / 设置 / 知识库打包 JSON）
- 更新 harness（`npm install -g @deepseek-ai/dsh@latest`）+ 版本显示
- 无边框窗口：拖动缩放、置顶、双击标题栏最大化、自定义背景（含裁切）、折射玻璃

## 界面预览

<div align="center">
  <img src="docs/images/BUKA-1.png" width="400" alt="BUKA 界面截图 1" />
  <img src="docs/images/BUKA-2.png" width="400" alt="BUKA 界面截图 2" />
</div>

## 技术栈

| 层 | 技术 |
| --- | --- |
| 窗口 | .NET 8 WinForms 无边框 + WebView2（Edge 内核），圆角 22px |
| 前端 | 纯 vanilla HTML/CSS/JS，单文件，无框架无构建 |
| 后端 | 程序 spawn `dsh web`，C# 做 RPC / WebSocket 代理 |
| 内置 | `Windows.Media.Ocr`（系统 OCR）、内置 Ollama（端口 `11435`） |
| 下载 | 自研多任务下载模块（`DownloadManager`） |

## 目录结构

```
.
├── .github/
│   └── workflows/build.yml       # GitHub Actions CI（restore + build）
├── src/
│   ├── dsh-gui/                  # 主程序（WinForms + WebView2 后端桥）
│   │   ├── Program.cs            #   窗口 + WebView2 装配（薄壳）
│   │   ├── MessageRouter.cs      #   消息路由（OCR/更新/版本/供应商）
│   │   ├── MessageRouter.Ollama.cs    #   内置 Ollama 相关消息
│   │   ├── MessageRouter.Platform.cs  #   平台/更新/进程相关消息
│   │   ├── MessageRouter.Search.cs    #   搜索/加密/备份相关消息
│   │   ├── HarnessBackend.cs     #   spawn `dsh web` + RPC/WS 代理
│   │   ├── OllamaManager.cs      #   内置 Ollama（独立目录/端口/下载/拉模型/embedding）
│   │   ├── DownloadManager.cs    #   多任务下载模块
│   │   ├── SkillMarket.cs        #   skill/MCP 市场（GitHub 搜索/下载/安装）
│   │   ├── GitHubMirror.cs       #   GitHub 加速镜像（统一模块 + 测速）
│   │   ├── WebSearch.cs          #   9 引擎网络搜索
│   │   ├── KnowledgeBase.cs      #   本地知识库（向量语义 + 关键词）
│   │   ├── DocumentParser.cs     #   PDF / Word 文本提取
│   │   ├── Log.cs / NativeMethods.cs
│   │   ├── dsh-gui.csproj
│   │   ├── icon.ico
│   │   └── ui/  index.html + styles.css + app.js + app-settings.js
│   └── dsh-installer/            # 自研安装器（WebView2 液态玻璃 UI）
│       ├── InstallerProgram.cs
│       ├── dsh-installer.csproj
│       └── ui/  index.html + styles.css + installer.js
├── scripts/
│   ├── build.ps1                 # 一键构建（发布到 dist/）
│   ├── package.ps1               # 自包含打包（x64/arm64 + node + harness + 便携 zip）
│   ├── build-installer.ps1       # 生成单文件安装包
│   ├── setup.iss                 # Inno Setup 安装包脚本
│   └── make_icon.ps1             # 从图片生成图标（白底 → 透明 → .ico）
├── packages/                     # vendor 的第三方 NuGet 包（见 packages/README.md）
├── tests/
│   └── DshGui.Tests/             # xunit 单元测试（DocumentParser 等）
├── docs/
│   ├── HANDOFF.md                # 交接文档（架构 / 协议 / 坑）
│   └── LEGACY-HANDOFF.md         # 早期交接文档（已过时，仅供考古）
├── BUKA.sln                      # 解决方案
├── NuGet.config                  # 本地包源 + nuget.org
├── CHANGELOG.md
├── CONTRIBUTING.md
├── SECURITY.md
├── README.md
└── LICENSE
```

## 构建 / 运行

依赖：**Windows 10/11** + **.NET 8 SDK** + **WebView2 Runtime**（系统一般自带）。

```powershell
# 一键构建（发布到 dist/，exe 与前端文件同目录）
.\scripts\build.ps1

# 或通过解决方案构建：
dotnet restore BUKA.sln
dotnet build BUKA.sln -c Release

# 或手动发布：
dotnet publish src/dsh-gui/dsh-gui.csproj -c Release -r win-x64 --self-contained false -o dist
```

运行：双击 `dist\BUKA.exe`。

### 第三方依赖（PdfPig）

PDF 解析用的 `UglyToad.PdfPig` 是自定义构建（`1.7.0-custom-5`），未发布到 nuget.org。
已将其 5 个 nupkg vendor 到 `packages/`，并由根目录 `NuGet.config` 指向本地源，
因此 `dotnet restore` 可直接还原，无需私有源或账号。详见 [`packages/README.md`](./packages/README.md)。

### 打包发布（自包含 + 安装包）

```powershell
# 1) 准备 Node 便携 zip（该目录被 gitignore，需自行下载）
#    下载 node-v24.16.0-win-x64.zip 与 node-v24.16.0-win-arm64.zip，放到 tools\node\

# 2) 自包含发布 + 便携 zip（输出 publish\win-x64、win-arm64）
.\scripts\package.ps1

# 3a) 生成单文件安装包（尾部追加 payload）
.\scripts\build-installer.ps1

# 3b) 或生成传统 Inno Setup 安装包（需 Inno Setup 6）
ISCC.exe /DAppArch=x64 /DPublishDir=<repo-root>\publish\win-x64 scripts\setup.iss
```

### 前端语法检查（不用开软件）

```powershell
node -e "['app.js','app-settings.js'].forEach(f=>new Function(require('fs').readFileSync('src/dsh-gui/ui/'+f,'utf8')))"
```

### 调试截图

```powershell
# 启动 3.5s 后抓取 WebView2 内容（WinExe 下用 Start-Process -Wait 或轮询文件）
BUKA.exe --screenshot path.png
```

## 架构（核心）

1. **启动流程**：`Program.Main` 创建 Form + WebView2，`HarnessBackend.StartAsync` spawn 一个独立的 `dsh web --port <空闲端口>`（用 node 跑 `%APPDATA%\npm\node_modules\@deepseek-ai\dsh\lib\bin.js`）。前端通过 WebView2 的 `postMessage` 与 C# 通信。
2. **消息桥**：前端 `window.chrome.webview.postMessage(obj)` → C# `e2.WebMessageAsJson` 收 → `PostWebMessageAsJson` 回推（marshal 到 UI 线程）。
3. **RPC 协议**（四象限信封）：`client-request` / `server-response` / `server-request` / `client-response`；HTTP 状态码只表达传输层，业务错误一律 `200 + result.ok=false`。
4. **事件流**：`ws://127.0.0.1:<port>/api/events.mux`（会话）与 `/api/events.host`（宿主）。
5. **信任围栏**：`file://` 页面 Origin 是 `"null"` 会被拦，所以必须走 C# 代理。

详见 [`docs/HANDOFF.md`](./docs/HANDOFF.md)。

## 路线图

1. 视觉读图：内置 Ollama 视觉模型（llama3.2-vision / qwen2.5vl）接图片 + 提示词，真正理解图片
2. 知识库进阶：更智能的分块排序（当前分块固定、余弦 + 关键词融合）
3. Skill / MCP 市场：接入魔搭（ModelScope）等国内源（当前仅 GitHub）
4. 模型拉取（`ollama pull`）做成可暂停 / 取消的下载任务
5. MCP 一键配置并启动（受 dsh 版本限制）

> GitHub 加速已内置：设置 → 通用 → GitHub 加速，配置加速源后所有下载走镜像（多选自动 fallback）。

## 致谢

本项目基于 **.NET 8** 与 **Microsoft WebView2** 构建，离不开以下开源项目与组件（完整许可证见 [`THIRD-PARTY-NOTICES.md`](./THIRD-PARTY-NOTICES.md)）：

- **DeepSeek harness（`@deepseek-ai/dsh`）**：后端核心，程序 spawn `dsh web` 提供 AI 能力。
- **Ollama**：内置本地模型运行时（独立端口 `11435`），支持拉取模型 / embedding。
- **UglyToad.PdfPig**：PDF 文本解析。
- **Node.js**：运行 harness 的 JavaScript 运行时（打包时随程序一起分发）。
- **Microsoft WebView2 / .NET 8**：窗口与 UI 承载。

后续计划引入并致谢的开源项目：**PaddleOCR / MiniCPM-V**、**ModelScope（魔搭）**、**SearXNG**、**RAGFlow / Dify**、**MCP Registry**。

## License

[MIT](./LICENSE)