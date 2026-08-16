# Usage: .\make_icon.ps1 [[-src] <input image>] [[-outIco] <output .ico>] [[-previewPng] <preview png>]
param(
    [string]$src = "src_icon.png",
    [string]$outIco = "icon.ico",
    [string]$previewPng = "icon_preview.png"
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$img = [System.Drawing.Bitmap]::FromFile($src)
$size = 256
$scaled = New-Object System.Drawing.Bitmap($size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb))
$g = [System.Drawing.Graphics]::FromImage($scaled)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
$g.Clear([System.Drawing.Color]::Transparent)
$g.DrawImage($img, 0, 0, $size, $size)
$g.Dispose()
$img.Dispose()

# white -> transparent (soft key on min channel)
for ($y = 0; $y -lt $size; $y++) {
  for ($x = 0; $x -lt $size; $x++) {
    $c = $scaled.GetPixel($x, $y)
    $r = [int]$c.R; $gg = [int]$c.G; $b = [int]$c.B
    $mn = $r
    if ($gg -lt $mn) { $mn = $gg }
    if ($b -lt $mn) { $mn = $b }
    if ($mn -ge 240) { $a = 0 }
    elseif ($mn -le 210) { $a = 255 }
    else { $a = [int](255.0 * (240 - $mn) / 30.0) }
    $scaled.SetPixel($x, $y, [System.Drawing.Color]::FromArgb($a, $r, $gg, $b))
  }
}

$scaled.Save($previewPng, [System.Drawing.Imaging.ImageFormat]::Png)

function Get-PngBytes($bmp) {
  $ms = New-Object System.IO.MemoryStream
  $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
  $bytes = $ms.ToArray()
  $ms.Dispose()
  return $bytes
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngList = New-Object 'System.Collections.Generic.List[byte[]]'
foreach ($s in $sizes) {
  $b = New-Object System.Drawing.Bitmap($s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb))
  $g2 = [System.Drawing.Graphics]::FromImage($b)
  $g2.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
  $g2.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
  $g2.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
  $g2.Clear([System.Drawing.Color]::Transparent)
  $g2.DrawImage($scaled, 0, 0, $s, $s)
  $g2.Dispose()
  $pngList.Add((Get-PngBytes $b))
  $b.Dispose()
}
$scaled.Dispose()

$count = $sizes.Count
$offset = 6 + 16 * $count
$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ms)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$count)
for ($i = 0; $i -lt $count; $i++) {
  $s = $sizes[$i]
  $wv = if ($s -ge 256) { 0 } else { $s }
  $bw.Write([Byte]$wv)
  $bw.Write([Byte]$wv)
  $bw.Write([Byte]0)
  $bw.Write([Byte]0)
  $bw.Write([UInt16]1)
  $bw.Write([UInt16]32)
  $bw.Write([UInt32]$pngList[$i].Length)
  $bw.Write([UInt32]$offset)
  $offset += $pngList[$i].Length
}
foreach ($p in $pngList) { $bw.Write($p) }
$bw.Flush()
[System.IO.File]::WriteAllBytes($outIco, $ms.ToArray())
$bw.Dispose()
$ms.Dispose()

Write-Output ("icon.ico written: {0} bytes" -f (Get-Item $outIco).Length)

# verify: check alpha distribution of the 256 preview
$chk = [System.Drawing.Bitmap]::FromFile($previewPng)
$opaque = 0; $transp = 0
for ($y = 0; $y -lt 256; $y += 4) {
  for ($x = 0; $x -lt 256; $x += 4) {
    $a = $chk.GetPixel($x, $y).A
    if ($a -gt 250) { $opaque++ } elseif ($a -lt 5) { $transp++ }
  }
}
$chk.Dispose()
Write-Output ("preview alpha: opaque={0}, transparent={1}, total_sampled={2}" -f $opaque, $transp, (64*64))
