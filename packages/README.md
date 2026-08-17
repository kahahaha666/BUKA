# 本地 NuGet 包（vendor）

这里存放仓库构建所需的、不在 nuget.org 上发布的第三方包。
根目录 `NuGet.config` 将本目录声明为 `local-packages` 源，
`dotnet restore` 会优先从本目录解析，其余包（WebView2、ProtectedData 等）从 nuget.org 拉取。

## UglyToad.PdfPig 1.7.0-custom-5

- 上游：[UglyToad/PdfPig](https://github.com/UglyToad/PdfPig)
- 源码 commit：`6ebcf528e098f0b88a4588e9d710a994c9c251e0`
- 说明：从上游某 commit 自行构建的包，命名 `1.7.0-custom-5` 以区别于官方 `0.1.x` 版本号。
  该版本未在 nuget.org 发布，故将 5 个 nupkg（`UglyToad.PdfPig` 及
  `Core` / `Fonts` / `Tokenization` / `Tokens` 依赖）vendor 于此，
  保证 `git clone` 后可直接还原构建，无需额外私有源或账号。
