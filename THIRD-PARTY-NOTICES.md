# 第三方组件与许可证说明（Third-Party Notices）

本项目（BUKA）使用了以下第三方组件、库与运行时。在此向其作者与社区表示感谢，并依各自许可证要求列出。

## 直接依赖（NuGet / 打包进程序）

| 组件 | 用途 | 许可证 | 来源 |
| --- | --- | --- | --- |
| **Microsoft.Web.WebView2** | UI 承载（Edge 内核） | [BSD-style / Microsoft 组件许可证](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4129.50/License) | https://www.nuget.org/packages/Microsoft.Web.WebView2 |
| **System.Security.Cryptography.ProtectedData** | API Key 的 Windows DPAPI 加密存储 | [MIT](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT) | .NET Runtime |
| **UglyToad.PdfPig**（`1.7.0-custom-5`） | PDF 文本解析 | [Apache License 2.0](https://github.com/UglyToad/PdfPig/blob/master/LICENSE) | 上游 commit `6ebcf528e098f0b88a4588e9d710a994c9c251e0`，vendor 于 `packages/`，详见 [`packages/README.md`](./packages/README.md) |
| **.NET 8** | 运行时与框架 | [MIT](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT) | https://dotnet.microsoft.com/ |

## 运行时与内置组件（随程序分发）

| 组件 | 用途 | 许可证 | 来源 |
| --- | --- | --- | --- |
| **DeepSeek harness（`@deepseek-ai/dsh`）** | 后端核心，程序 spawn `dsh web` 提供 AI 能力 | DeepSeek 相关许可（见其 npm 包 / 仓库） | https://www.npmjs.com/package/@deepseek-ai/dsh |
| **Ollama** | 内置本地模型运行时（独立端口 `11435`） | [MIT](https://github.com/ollama/ollama/blob/main/LICENSE) | https://github.com/ollama/ollama |
| **Node.js** | 运行 harness 的 JavaScript 运行时（打包时随程序分发，`v24.16.0`） | [MIT](https://github.com/nodejs/node/blob/main/LICENSE) | https://nodejs.org/ |

## 说明

- 上表中「来源」列给出的 commit / 版本号，与 `packages/README.md`、各 `*.csproj`、`scripts/package.ps1` 中的引用保持一致。
- 若第三方组件的许可证要求附上完整许可证文本，请以上表「许可证」列链接中的官方文本为准。
- 本项目自身的代码以 [MIT 许可证](./LICENSE) 发布，第三方组件的权利归其各自作者所有。
