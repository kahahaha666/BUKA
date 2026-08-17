# 贡献指南

欢迎提交 Issue 与 Pull Request。请先阅读以下约定。

## 本地开发

依赖：**Windows 10/11**、**.NET 8 SDK**、**WebView2 Runtime**（系统一般自带）。

```powershell
# 还原（vendor 的第三方包见 packages/README.md，其余从 nuget.org 拉取）
dotnet restore BUKA.sln

# 构建
dotnet build BUKA.sln -c Release

# 或一键发布到 dist/
.\scripts\build.ps1
```

## 提交规范

- 提交信息使用 [Conventional Commits](https://www.conventionalcommits.org/zh-hans/)：`feat:` / `fix:` / `docs:` / `refactor:` / `chore:`。
- 一个提交只做一件事，避免把无关改动混在一起。
- 不要提交构建产物（`bin/`、`obj/`、`dist/`、`publish/`、`tools/` 已被 `.gitignore` 忽略）。
- 不要提交任何 API Key、凭证或 `.env` 文件。

## 代码风格

- C# / 前端均遵循 `.editorconfig`（UTF-8、CRLF、4 空格缩进）。
- 前端为纯 vanilla HTML/CSS/JS，无框架无构建，改完无需打包。
- 后端消息路由集中在 `MessageRouter*.cs`，新增能力时保持现有消息信封（`t` + `id` + `ok`）约定。

## 发布流程

1. 更新 `README.md`、`CHANGELOG.md` 与各 csproj 中的 `<Version>`。
2. `.\scripts\package.ps1` 生成自包含发布目录与便携 zip（需先准备 Node zip，见 `scripts/package.ps1` 顶部说明）。
3. `.\scripts\build-installer.ps1` 生成单文件安装包；或 `scripts\setup.iss` 生成 Inno Setup 安装包。
