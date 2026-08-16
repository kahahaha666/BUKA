# 生成单文件安装包：编译 installer（self-contained）+ 尾部追加 payload。
# 前置：先运行 scripts\package.ps1 生成 publish\win-x64 / win-arm64（含 node + harness）。
$ErrorActionPreference = 'Stop'

$root    = Split-Path -Parent $PSScriptRoot
$outRoot = Join-Path $root 'publish'
$version = '1.0.0'

foreach ($rid in @('win-x64', 'win-arm64')) {
    $arch    = if ($rid -eq 'win-x64') { 'x64' } else { 'arm64' }
    $pubDir  = Join-Path $outRoot $rid
    if (-not (Test-Path (Join-Path $pubDir 'dsh-gui.exe'))) { throw "missing $pubDir (run package.ps1 first)" }

    # 1. payload.zip = publish 目录直接内容
    $payloadZip = Join-Path $outRoot "payload-$rid.zip"
    if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }
    Write-Host "=== zipping payload $rid ... ==="
    Compress-Archive -Path (Join-Path $pubDir '*') -DestinationPath $payloadZip -Force

    # 2. 编译 installer（self-contained 单文件）
    $installerPub = Join-Path $outRoot "installer-$rid"
    Write-Host "=== publish installer $rid ... ==="
    dotnet publish (Join-Path $root 'src\dsh-installer\dsh-installer.csproj') -c Release -r $rid --self-contained true -o $installerPub
    if ($LASTEXITCODE -ne 0) { throw "installer publish $rid failed" }
    $installerExe = Join-Path $installerPub 'BUKA-Installer.exe'

    # 3. 尾部追加 payload：最后 8 字节写 payload 长度
    $final = Join-Path $outRoot "BUKA-Installer-$arch-v$version.exe"
    Copy-Item $installerExe $final -Force
    $payloadBytes = [System.IO.File]::ReadAllBytes($payloadZip)
    $fs = [System.IO.File]::Open($final, [System.IO.FileMode]::Append)
    $fs.Write($payloadBytes, 0, $payloadBytes.Length)
    $lenBytes = [System.BitConverter]::GetBytes([Int64]$payloadBytes.Length)
    $fs.Write($lenBytes, 0, 8)
    $fs.Close()

    Remove-Item $payloadZip -Force
    Write-Host "done: $final"
}
Write-Host "Installers ready in $outRoot"
