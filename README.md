# DeepSeek Harness GUI（dsh-gui）

> 一个 Codex 风格的 **DeepSeek Harness 桌面客户端**（液态玻璃 UI）。
> 把命令行里的 DeepSeek Harness 包成一个能点的桌面应用，让 AI 编码 Agent 在这个界面里跑。

[![.NET](https://img.shields.io/badge/.NET-8-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Windows](https://img.shields.io/badge/Windows-10%2B-0078D6?logo=windows)](https://www.microsoft.com/windows)
[![License](https://img.shields.io/badge/License-MIT-2ea44f)](./LICENSE)

## 这是什么

DeepSeek Harness（`@deepseek-ai/dsh`）本身是一个命令行工具。本项目把它封装成带图形界面的桌面程序：

- **后端已接通**：程序自己 spawn 一个 `dsh web`，通过 C# 代理 RPC + WebSocket 事件流给前端，实现真 streaming、工具卡片、会话/技能/模型/预设全打通。
- **内置 OCR**：`Windows.Media.Ocr`（zh-Hans 优先），图片转文字，无需额外模型。
- **内置 Ollama**：独立目录 + 独立端口（`11435`），不影响用户自带的 Ollama。
- **多任务下载管理器**：多镜像 / 断点续传 / 暂停续传取消 / 速度 / 并发可调。

## 功能特性

- 会话：多标签页 + 历史（`session.list` / `session.history`，含自动压缩 shadow 处理）
- 技能（`skill.list`）、工作方式预设（`agentPreset.list` → `session.create`）、模型选择器（按供应商分组，每会话独立）
- 底部输入框：附件(+)/联网(地球)/深度思考(大脑)/OCR(扫描) + 模型下拉 + 发送
- 深度思考（`reasoningEffort`）、联网（软开关）、权限（`settings.update`）
- 上下文用量条 + 自动压缩卡片（查看 / 复制 / 下载精简内容）
- 内置 OCR、内置 Ollama（下载 / 启动 / 拉取模型）
- 多任务下载管理器（弹窗查看任务列表）
- 更新 harness（`npm install -g @deepseek-ai/dsh@latest`）+ 版本显示
- 无边框窗口：拖动缩放、置顶、双击标题栏最大化、自定义背景（含裁切）、折射玻璃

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
├── src/
│   └── dsh-gui/            # C# 源码（WinForms + WebView2 后端桥）
│       ├── Program.cs       #   窗口 + WebView2 + 消息桥 + 所有后端能力
│       ├── HarnessBackend.cs#   spawn `dsh web` 并代理 RPC + WS 事件流
│       ├── OllamaManager.cs #   内置 Ollama（独立目录/端口/下载/模型拉取）
│       ├── DownloadManager.cs#  多任务下载模块
│       ├── dsh-gui.csproj
│       ├── icon.ico
│       └── ui/index.html    #   整个界面（单文件 HTML/CSS/JS）
├── scripts/
│   ├── build.ps1            # 一键构建（发布到 dist/）
│   └── make_icon.ps1        # 从图片生成图标（白底 → 透明 → .ico）
├── docs/
│   ├── HANDOFF.md           # 交接文档（架构 / 协议 / 坑，给接续开发的 agent）
│   └── LEGACY-HANDOFF.md    # 早期交接文档（已过时，仅供考古）
├── dist/                    # 构建产物（gitignore，构建后生成）
├── README.md
└── LICENSE
```

## 构建 / 运行

依赖：系统需已安装 **.NET 8 运行时** 与 **WebView2 Runtime**（Win10/11 一般自带）。

```powershell
# 一键构建（发布到 dist/，exe 与 index.html 同目录）
.\scripts\build.ps1

# 或手动：
dotnet publish src/dsh-gui/dsh-gui.csproj -c Release -r win-x64 --self-contained false -o dist
```

运行：双击 `dist\dsh-gui.exe`。

### 前端语法检查（不用开软件）

```powershell
node -e "new Function(require('fs').readFileSync('src/dsh-gui/ui/index.html','utf8').match(/<script>([\s\S]*?)<\/script>/)[1])"
```

### 调试截图

```powershell
# 启动 3.5s 后抓取 WebView2 内容（WinExe 下用 Start-Process -Wait 或轮询文件）
dsh-gui.exe --screenshot path.png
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
2. 知识库（RAG）：传文档让 agent 检索回答（RAGFlow / Dify / ChromaDB）
3. Project 分组：多对话归组，知识库也能建 project
4. Skill / MCP 市场：从魔搭（ModelScope）/ GitHub 搜索下载，复用 DownloadManager
5. 多搜索引擎可选：Google / Bing / 百度等（harness `ctx.web` 多 provider）
6. 模型拉取（`ollama pull`）做成可暂停 / 取消的下载任务

> 所有下载必须走国内镜像（见 `OllamaManager.BuildGithubMirrors`，gh-proxy 系）。

## 致谢

本项目基于 [DeepSeek Harness](https://www.npmjs.com/package/@deepseek-ai/dsh)（`@deepseek-ai/dsh`）、**.NET 8** 与 **Microsoft WebView2** 构建。后续计划引入并致谢的开源项目：**Ollama**、**PaddleOCR / MiniCPM-V**、**ModelScope（魔搭）**、**SearXNG**、**RAGFlow / Dify**、**MCP Registry**。

## License

[MIT](./LICENSE)
