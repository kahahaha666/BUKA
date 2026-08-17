# 安全策略

## 报告漏洞

如发现安全漏洞，请使用 GitHub 的 **私有漏洞报告**（Security Advisory）或邮件联系维护者，
切勿在公开 Issue / 讨论中披露细节。维护者会尽快确认并修复。

## API Key 处理

- BUKA 将用户输入的 API Key 使用 Windows DPAPI（`System.Security.Cryptography.ProtectedData`）加密后存储，
  不以明文落盘，也不写入日志。
- 请勿在 Issue、日志或仓库中粘贴真实 API Key；泄露后应立即在对应服务商处吊销。

## 依赖

第三方依赖（`UglyToad.PdfPig` 等）来源与版本见 `packages/README.md` 及各 csproj 文件。
如发现依赖存在已知漏洞，请通过上述渠道反馈。
