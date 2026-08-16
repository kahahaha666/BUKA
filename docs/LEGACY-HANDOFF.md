> ⚠️ 本文档是早期交接文档，已过时，以 [`HANDOFF.md`](./HANDOFF.md) 为准，仅供考古参考。

# DeepSeek Harness 桌面图形界面 — 交接文档（LEGACY）

> 这是一份给「下一个对话 / 下一个 agent」的接续说明。读完即可无缝继续。

## 一句话现状

正在给 DeepSeek Harness 做一个 Codex 风格的**桌面图形界面**（液态玻璃 UI）。**后端已接通**：聊天/Agent 真跑（流式打字 + 工具卡片 + 审批自动放行 + 问题内联作答），会话历史/技能/模型/工作方式预设都从 harness 实时拉取。还剩 MCP 配置、模型 API Key 配置、技能真正注入上下文、流断开重连等。

## 交付物位置

| 文件 | 说明 |
|---|---|
| `D:\Kahahaha\Documents\123\dsh-gui.exe` | 桌面程序（.NET 8 WinForms + WebView2，单文件） |
| `D:\Kahahaha\Documents\123\index.html` | **整个界面**（单个自包含 HTML/CSS/JS） |
| `C:\Users\Kahahaha\.dsh\dsh-gui\` | 源码：`Program.cs`、`HarnessBackend.cs`、`dsh-gui.csproj`、`ui/index.html`、`icon.ico`、`publish/` |
| 桌面快捷方式 | `DeepSeek Harness` → 指向 workspace 的 exe |

（另有旧的终端版 TUI 在 `C:\Users\Kahahaha\.dsh\profiles\tui\`，已废弃。）

## 技术栈

- 窗口：.NET 8 WinForms 无边框 + WebView2（Edge 内核）。拖动 `-webkit-app-region: drag`；圆角 `SetWindowRgn`+`CreateRoundRectRgn` 裁 **22px**；窗口控制走 `WebMessageReceived` 桥。
- 前端：纯 vanilla JS，液态玻璃暗色主题。
- 后端：**桌面程序自己 spawn 一个 `dsh web`**，再通过 C# 代理 RPC 与 WebSocket 事件流给 WebView2（因为 harness 有浏览器信任围栏，`file://` 页面直接 fetch 会被 403，必须走 C#）。

## 后端桥架构（本次接上的核心）

- `HarnessBackend.cs`：`StartAsync()` 找空闲端口 → spawn `node <...@deepseek-ai/dsh/lib/bin.js> web --port <port>` → 轮询 GET `/` 直到就绪；`RpcAsync()` POST 一元 RPC；`RespondAsync()` 应答审批/问题；`OpenStreamAsync()` 用 `ClientWebSocket` 连 `/api/events.mux` 逐帧回推；`Dispose()` 杀进程树。
- `Program.cs`：`WebMessageReceived` 解析前端 JSON 消息 `{t:'rpc'|'respond'|'open'|'close', ...}`，`Task.Run` 转发给后端，`PostWebMessageAsJson` 回推 `{t:'rpc'|'rpc-err'|'frame'|'stream-closed'|'status'}`。注意：payload 是 `JsonElement`，`using(doc)` 释放前必须 `.Clone()`，否则后台任务读它抛 `ObjectDisposedException`（已修）。
- `ui/index.html`：`Backend`（WebView2 消息桥）+ `rpc(method,payload)`/`openStream('mux', onFrame)`；`handleFrame` 按 `sessionId` 过滤、把 `assistant/chunk`(text-delta)→流式、`tool/call`/`tool/result`→工具卡片、`turn/end`→提交落库。

## RPC 协议速查（已逆向清楚，下次省很多时间）

- **四象限信封**（全在 `dsh-host-apiproxy`）：
  - `ClientRequest` = `{type:'client-request', rpcId, method, payload}`，POST `/api/<method>`，响应是 `{type:'server-response', rpcId, result:{ok, value|error}}`。
  - `ClientResponse` = `{type:'client-response', rpcId, result:{ok:true, value}}`，POST `/api/respond`（应答审批/问题，rpcId 是服务端帧的稳定 id）。
  - `ServerRequest` = `{type:'server-request', rpcId, method, payload}`，走 **WebSocket**（`/api/events.mux` 会话流、`/api/events.host` 宿主流）；`method` 即帧类型。
  - HTTP 状态码只表达传输层（404/415/400/500）；业务错误一律 200 + `result.ok:false`。
- **方法**：`session.list/create/prompt/history/models/selectModel/rename/fork/cancel`、`workspace.list/...`、`skill.list`（需 `{sessionId}`）、`agentPreset.list/select/...`、`llm.providers/models`、`settings.*`、`credentials.*`、`subagent.*`、`host.*`、`goal.*`。
- **关键 payload**：
  - `session.create({workspaceId?, cwd?, agentPreset?})` → `{sessionId, agentPreset?}`；`session.prompt({sessionId, mode:'queue'|'steer', content:[{type:'text',text}|{type:'image',mediaType,data(base64),name?}]})`。
  - `session.list({cursor?})` → `{items:[{sessionId,updatedAt,running,blank,cwd,agentPreset,projections.values.title,...}]}`。
  - `session.history({sessionId,beforeSeq?,maxMessages?})` → `{events:[{event:{type,seq,time,data},view?}],hasMore}`。
- **事件类型**（`session/event` 帧的 `event.type`，数据在 `event.data`）：
  - `user/message`（data=UserMessage：`{content:[{type:'text',text}|...], source:{kind:'user'}}`）
  - `assistant/chunk`（data=`{chunk:{type:'text-delta',text}|'reasoning-delta'|'tool-call-delta'|'block-end'|'usage'|'finish'}`，`text-delta` 流式）
  - `assistant/message`（data=`{message:{content:[{type:'text',text}|{type:'tool-call',id,name,arguments}]}}`，权威定稿）
  - `tool/call`（data=`{callId,name,arguments}`）、`tool/result`（data=`{message:{content:[{type:'tool-result',toolCallId,content,isError}]}}`）
  - `turn/start`/`turn/end`、`step/start`/`step/end`、`todo/write` 等。
- **Mux 帧**（顶层 `payload.type`）：`session/event`、`session/subscribed`、`approval/requested`（应答 value=`{sessionId,approvalId,outcome:'allowed-once'|'rejected'}`）、`question/requested`（应答 value=`{sessionId,answer:{answers:[{id,selected:[label],custom?}]}}`）、`session/queue`、`stream/error` 等。Mux 是**全局流**（所有会话的事件都进来），客户端按 sessionId 过滤，**无需订阅握手**。
- **信任围栏**（`dsh-client-connection` 的 `isTrustedApiRequest`）：Host 必须 loopback/受信；`sec-fetch-site` 非 `cross-site`；有 `Origin` 时其 host 必须 == Host host。`file://` 页面 → `Origin: null` + `sec-fetch-site: cross-site` → 403，所以**必须走 C# 代理**（C# 无 Origin，loopback 直接过）。

## 已完成

- **后端接通**：spawn + 代理 + 真 streaming + 工具卡片（含耗时/展开输出/错误态）+ 审批自动 `allowed-once` + 问题内联选项作答。
- **会话历史**：`session.list` → 历史视图（标题/预设/运行中/时间），点击 `session.history` 加载并渲染（user/assistant/tool 交错）。
- **技能**：`skill.list`（会话级）实时列表；**模型**：`llm.providers`/`llm.models` 真实供应商与激活态；**工作方式**：`agentPreset.list` 真实预设 → 新建会话时 `session.create({agentPreset})`。
- 标题栏后端状态点（连接中/已连接/未连接）。
- **无边框窗口**：标题栏拖动移动 + 四边/四角拖动缩放（前端边缘检测 → `SendMessage(WM_NCLBUTTONDOWN, HT*)`）+ 双击标题栏最大化 + 最小尺寸。
- **自动压缩显性化**：输入框上方有「上下文用量」进度条（读 `contextPressure` 投影：`projectedTokens/contextWindow`，≥70% 变黄、≥90% 变红）；harness 自身已内置自动压缩（`dsh-compaction-basic`，`auto:true`，阈值 80% 窗口），压缩发生时弹「📦 上下文已自动精简」卡片，含「查看精简内容」按钮展开 `<compacted-summary>` 摘要。历史折叠用两遍扫描（`source.plugin==='compact'` 的 checkpoint `user/message` 通过 `sourceEventSeqs` shadow 掉被替换的旧事件）。
- 前端壳全部保留：会话标签页、侧栏、五模式、液态玻璃、markdown/高亮/复制、附件（图片会进 prompt 的 image part）、自定义背景、深色滚动条。
- **全局按钮弹性手感**（`button:active` 缩放 + 回弹缓动）。
- **压缩卡片导出**：卡片上加「复制」（剪贴板）和「下载」（`.md`，走 WebView2 `DownloadStarting` 存到 Downloads）。
- **关于与更新**：设置页显示 GUI 版本 + 已装 harness 版本（读 `%APPDATA%\npm\node_modules\@deepseek-ai\dsh\package.json`）；「更新 DeepSeek Harness」按钮跑 `npm install -g @deepseek-ai/dsh@latest`（C# `cmd /c ... 2>&1`）。
- **深度思考开关**：`session.models` 取 current → `session.selectModel({..., reasoningEffort:'max'|'high'})`（当前模型 efforts 为 off/high/max，默认 high）。
- **联网开关**：软开关——关掉时在下次 prompt 前置一段「请勿使用联网搜索/抓取」指令（harness 无 per-session 硬禁用 web 的 RPC）。

## 还没做（下一步，按优先级）

1. **MCP 真配置**（harness 内置 `dsh-mcp-client`，走 `settings` 或专用方法）。
2. **模型 API Key 真配置**（`credentials.set` / `settings.update` + `llm.discoverModels`），把「模型」页的「连接」按钮做活。
3. **技能拖拽 → 真正注入会话上下文**（现在拖拽只弹 toast，未调用任何 RPC）。
4. **流断开重连**：mux 断线后 `muxClose` 不会重开；可监听 `stream-closed` 后重连 + 重放。
5. **审批让用户选择**（现在自动放行，契合 danger-full-access，但更稳妥是弹卡片）。
6. 会话标题同步（`session.rename` / 用 `projections.values.title` 回填 tab）。

## 关键技术事实

- harness profile 在 `C:\Users\Kahahaha\.dsh\profiles\`；`node` 在 `C:\Program Files\nodejs\node.exe`；dsh 入口 `%APPDATA%\npm\node_modules\@deepseek-ai\dsh\lib\bin.js`（`HarnessBackend.ResolveNode/ResolveDshBin` 已处理）。
- 内置：`dsh-mcp-client`、`dsh-llm-pi-ai`（多供应商）、`dsh-skill-filesystem`、`dsh-agent-presets`。
- 四个预设：standard / code / minimal / cordis（`agentPreset.list` 返回中文名）；默认 `cordis`。前端「聊天模式」无对应预设，映射为不传 `agentPreset`。
- 当前默认模型 `deepseek-official/deepseek-v4-pro`；`permission.defaultPreset: danger-full-access`。
- **注意**：GUI spawn 的 `dsh web` 与 agent 自己的 `dsh web`（3080）共享同一个 `~/.dsh` 会话存储——GUI 历史里会看到本 agent 的会话，属预期（同一 profile）。

## 重建 exe

```powershell
cd C:\Users\Kahahaha\.dsh\dsh-gui
dotnet publish dsh-gui.csproj -c Release -r win-x64 --self-contained false -o publish
# 然后把 publish/dsh-gui.exe + ui/index.html 复制到 D:\Kahahaha\Documents\123\
```

`HarnessBackend.cs` 会被 SDK 项目自动编译，无需改 csproj。

## 调试/验证手段

- 截图：`dsh-gui.exe --screenshot <path.png>`（加载 3.5s 后抓 WebView2；注意 WinExe 下 PowerShell `&` 不等待，用 `Start-Process -Wait` 或轮询文件）。
- 后端就绪后可用 `Get-CimInstance Win32_Process -Filter "Name='node.exe'"` 找到 spawn 的 `bin.js web --port <N>`，再 `Invoke-WebRequest http://127.0.0.1:<N>/api/session.list`（POST 信封）探测。
- WebSocket 可用 `System.Net.WebSockets.ClientWebSocket` 连 `ws://127.0.0.1:<N>/api/events.mux` 验证（无 Origin 直接过信任围栏）。
- 语法检查：`node -e "new Function(fs.readFileSync('ui/index.html','utf8').match(/<script>([\s\S]*?)<\/script>/)[1])"`。
- 像素采样：PowerShell `System.Drawing.Bitmap.GetPixel` 验证「渲染了、非白屏」（当前模型可能看不了图）。

## 已知坑

- `SetWindowRgn` 圆角有锯齿 + 丢系统阴影（用户已接受）。
- `file://` 下 localStorage 跨启动可能不可靠；会话本体已走 harness，只有 tab 元信息/背景/模式存 localStorage。
- exe 框架依赖（需系统 .NET 8 运行时，机器已装）；WebView2 runtime 需预装（已装）。
- 两个 `dsh web` 实例并存时共享会话存储（见上）。
