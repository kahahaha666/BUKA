# One-shot build for dsh-gui: publishes to dist/ (exe + index.html side by side).
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $root 'src\dsh-gui\dsh-gui.csproj'
$dist = Join-Path $root 'dist'
$ui   = Join-Path $root 'src\dsh-gui\ui\index.html'

if (-not (Test-Path $proj)) { throw "Project file not found: $proj" }

dotnet publish $proj -c Release -r win-x64 --self-contained false -o $dist
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# csproj copies index.html automatically; this is a safety net to keep it beside the exe.
Copy-Item $ui (Join-Path $dist 'index.html') -Force

Write-Host "Build complete: $dist"
Write-Host "Run: $dist\dsh-gui.exe"
