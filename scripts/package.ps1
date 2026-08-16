# One-shot packaging: self-contained publish (x64 + arm64) + portable zips.
# 输出：publish\win-x64\  win-arm64\  以及对应的 -portable.zip
$ErrorActionPreference = 'Stop'

$root    = Split-Path -Parent $PSScriptRoot
$proj    = Join-Path $root 'src\dsh-gui\dsh-gui.csproj'
$outRoot = Join-Path $root 'publish'
$version = '1.0.0'

if (-not (Test-Path $proj)) { throw "Project not found: $proj" }
New-Item -ItemType Directory -Force -Path $outRoot | Out-Null

foreach ($rid in @('win-x64', 'win-arm64')) {
    $pubDir = Join-Path $outRoot $rid
    Write-Host "=== publish $rid (self-contained) ==="
    dotnet publish $proj -c Release -r $rid --self-contained true -o $pubDir
    if ($LASTEXITCODE -ne 0) { throw "publish $rid failed" }

    $zip = Join-Path $outRoot ("dsh-gui-" + $rid + "-v" + $version + "-portable.zip")
    Write-Host "=== zip: $zip ==="
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Compress-Archive -Path (Join-Path $pubDir '*') -DestinationPath $zip -Force
}

Write-Host "Packaging complete: $outRoot"
Get-ChildItem $outRoot -Filter '*.zip' | Select-Object Name, @{N='MB';E={[math]::Round($_.Length/1MB,1)}}
