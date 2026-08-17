# Changelog

本项目遵循 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/) 格式，版本号遵循 [SemVer](https://semver.org/lang/zh-CN/)。

## [Unreleased]

## [1.0.0] - 2026-02

首个公开版本。核心能力如下：

### 新增

- **后端接通**：程序 spawn 独立 `dsh web`，通过 C# 代理 RPC + WebSocket 事件流，实现真 streaming、工具卡片、会话/技能/模型/预设全打通。
- **会话**：多标签页 + 历史（含自动压缩 shadow 处理）+ 分组 project，每会话独立模型选择。
- **模型供应商**：内置 30+ 家供应商，支持自定义 OpenAI 格式 / 本地部署端点，自动发现模型与测试连通。
- **网络搜索**：9 引擎（免 key：DuckDuckGo / Bing 网页版 / 百度 / 搜狗；需 key：Bing / Google / Brave / Tavily / Serper），结果可一键发送到会话。
- **本地知识库**：按分组隔离，支持 txt/md/PDF/Word，Ollama embedding 向量语义检索 + 关键词兜底，对话自动注入相关片段（RAG）。
- **附件抽文字**：拖入 PDF/Word/txt 自动提取文字注入上下文。
- **内置 OCR**：`Windows.Media.Ocr`（zh-Hans 优先），图片转文字，无需额外模型。
- **内置 Ollama**：独立目录 + 独立端口（`11435`），下载 / 启动 / 拉取模型 / embedding，不影响用户自带 Ollama。
- **多任务下载管理器**：多镜像 / 断点续传 / 暂停续传取消 / 速度 / 并发可调。
- **GitHub 加速**：设置里配置加速源（多选 fallback），所有 GitHub 下载走加速。
- **技能 / MCP 市场**：GitHub 搜索 / 下载 / 安装（MCP 仅下载，接入待 dsh 版本支持）。
- **数据备份**：一键导出 / 导入（会话 / 分组 / 设置 / 知识库打包 JSON）。
- **深度思考**（`reasoningEffort`）与权限（`settings.update`）；审批 / 选择题以液态玻璃卡片呈现。
- **无边框窗口**：拖动缩放、置顶、双击标题栏最大化、自定义背景（含裁切）、折射玻璃。
- **更新 harness**：`npm install -g @deepseek-ai/dsh@latest` + 版本显示。
- **安装包**：Inno Setup 安装脚本（`scripts/setup.iss`）+ 自研 WebView2 液态玻璃安装器（`src/dsh-installer`），x64 / arm64 双架构，WebView2 运行时自动检测引导安装。
