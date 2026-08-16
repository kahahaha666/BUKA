# One-shot packaging: self-contained publish (x64 + arm64) + bundled node + harness + portable zips.
# Output: publish\win-x64\  win-arm64\  plus corresponding -portable.zip
$ErrorActionPreference = 'Stop'

$root    = Split-Path -Parent $PSScriptRoot
$proj    = Join-Path $root 'src\dsh-gui\dsh-gui.csproj'
$outRoot = Join-Path $root 'publish'
$version = '1.0.0'
$nodeVersion = 'v24.16.0'

if (-not (Test-Path $proj)) { throw "Project not found: $proj" }
New-Item -ItemType Directory -Force -Path $outRoot | Out-Null

# packaging source: the globally installed harness
$dshSrc = Join-Path $env:APPDATA 'npm\node_modules\@deepseek-ai\dsh'
if (-not (Test-Path $dshSrc)) { throw "missing @deepseek-ai/dsh at $dshSrc (run: npm install -g @deepseek-ai/dsh)" }

foreach ($rid in @('win-x64', 'win-arm64')) {
    $pubDir = Join-Path $outRoot $rid
    $arch   = if ($rid -eq 'win-x64') { 'x64' } else { 'arm64' }

    Write-Host "=== publish $rid (self-contained) ==="
    dotnet publish $proj -c Release -r $rid --self-contained true -o $pubDir
    if ($LASTEXITCODE -ne 0) { throw "publish $rid failed" }

    # portable node: extract zip -> node\ dir
    $nodeZip = Join-Path $root "tools\node\node-$nodeVersion-win-$arch.zip"
    if (-not (Test-Path $nodeZip)) { throw "missing node zip: $nodeZip" }
    $tmpNode = Join-Path $outRoot "node-tmp-$rid"
    if (Test-Path $tmpNode) { Remove-Item $tmpNode -Recurse -Force }
    Expand-Archive $nodeZip -DestinationPath $tmpNode -Force
    $nodeDir  = Get-ChildItem $tmpNode -Directory | Select-Object -First 1
    $nodeDest = Join-Path $pubDir 'node'
    if (Test-Path $nodeDest) { Remove-Item $nodeDest -Recurse -Force }
    Move-Item $nodeDir.FullName $nodeDest
    Remove-Item $tmpNode -Recurse -Force

    # harness (self-contained)
    $dshDest = Join-Path $pubDir 'dsh'
    if (Test-Path $dshDest) { Remove-Item $dshDest -Recurse -Force }
    Write-Host "    copying harness (~246MB, wait)..."
    Copy-Item $dshSrc $dshDest -Recurse -Force

    # portable zip
    $zip = Join-Path $outRoot ("dsh-gui-" + $rid + "-v" + $version + "-portable.zip")
    Write-Host "=== zip: $zip ==="
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Compress-Archive -Path (Join-Path $pubDir '*') -DestinationPath $zip -Force
}

Write-Host "Packaging complete: $outRoot"
Get-ChildItem $outRoot -Filter '*.zip' | Select-Object Name, @{N='MB';E={[math]::Round($_.Length/1MB,1)}}
