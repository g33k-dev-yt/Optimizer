# Generates assets\icon.ico (multi-size: 16/24/32/48/64/128 as 32bpp DIB, 256 as PNG)
param([string]$Out = (Join-Path $PSScriptRoot "..\assets\icon.ico"))
Add-Type -AssemblyName System.Drawing

function New-RoundedPath([single]$X, [single]$Y, [single]$W, [single]$H, [single]$R) {
  $p = New-Object System.Drawing.Drawing2D.GraphicsPath
  $rr = [Math]::Min($R, [Math]::Min($W, $H) / 2.0)
  $d = $rr * 2.0
  if ($d -le 0.01) { $p.AddRectangle((New-Object System.Drawing.RectangleF $X, $Y, $W, $H)); return $p }
  $p.AddArc($X, $Y, $d, $d, 180, 90)
  $p.AddArc(($X + $W - $d), $Y, $d, $d, 270, 90)
  $p.AddArc(($X + $W - $d), ($Y + $H - $d), $d, $d, 0, 90)
  $p.AddArc($X, ($Y + $H - $d), $d, $d, 90, 90)
  $p.CloseFigure()
  return $p
}

function New-BoltBitmap([int]$S) {
  $bmp = New-Object System.Drawing.Bitmap $S, $S, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
  $g.Clear([System.Drawing.Color]::Transparent)
  $k = $S / 256.0

  # flat accent-blue rounded square (Fluent style, reads well at 16 px)
  $r = 56.0 * $k
  $tile = New-RoundedPath 0 0 $S $S $r
  $rect = New-Object System.Drawing.RectangleF 0, 0, $S, $S
  $c1 = [System.Drawing.Color]::FromArgb(255, 74, 147, 248)   # #4A93F8
  $c2 = [System.Drawing.Color]::FromArgb(255, 43, 111, 214)   # #2B6FD6
  $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $c1, $c2, 90.0
  $g.FillPath($bg, $tile)

  # three ascending rounded bars: the optimizer mark (bar = 34, gap = 20, bottom = 196)
  $barW = 34.0 * $k
  $gap = 20.0 * $k
  $total = 3.0 * $barW + 2.0 * $gap
  $x0 = ($S - $total) / 2.0
  $bottom = 196.0 * $k
  $heights = @(44.0, 82.0, 120.0)
  $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 250, 252, 255))
  for ($i = 0; $i -lt 3; $i++) {
    $h = $heights[$i] * $k
    $bx = $x0 + $i * ($barW + $gap)
    $bar = New-RoundedPath ([single]$bx) ([single]($bottom - $h)) ([single]$barW) ([single]$h) ([single](11.0 * $k))
    $g.FillPath($white, $bar)
    $bar.Dispose()
  }
  $white.Dispose()

  # hairline inner highlight
  $penW = [Math]::Max(1.0, 4.0 * $k)
  $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(46, 255, 255, 255)), ([float]$penW)
  $inset = $penW / 2.0
  $hl = New-RoundedPath ([single]$inset) ([single]$inset) ([single]($S - $penW)) ([single]($S - $penW)) ([single]([Math]::Max(1.0, $r - $inset)))
  $g.DrawPath($pen, $hl)
  $hl.Dispose(); $pen.Dispose()

  $g.Dispose()
  return $bmp
}

function Get-PngBytes([System.Drawing.Bitmap]$bmp) {
  $ms = New-Object System.IO.MemoryStream
  $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
  return $ms.ToArray()
}

function Get-DibBytes([System.Drawing.Bitmap]$bmp) {
  $w = $bmp.Width; $h = $bmp.Height
  $ms = New-Object System.IO.MemoryStream
  $bw = New-Object System.IO.BinaryWriter $ms
  # BITMAPINFOHEADER
  $bw.Write([int32]40); $bw.Write([int32]$w); $bw.Write([int32]($h * 2))
  $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int32]0)
  $maskStride = [int](([Math]::Floor(($w + 31) / 32)) * 4)
  $bw.Write([int32]($w * $h * 4 + $maskStride * $h))
  $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([int32]0)
  # XOR pixels bottom-up BGRA
  for ($y = $h - 1; $y -ge 0; $y--) {
    for ($x = 0; $x -lt $w; $x++) {
      $c = $bmp.GetPixel($x, $y)
      $bw.Write([byte]$c.B); $bw.Write([byte]$c.G); $bw.Write([byte]$c.R); $bw.Write([byte]$c.A)
    }
  }
  # AND mask (all zero = opaque)
  $zeros = New-Object 'byte[]' ($maskStride)
  for ($y = 0; $y -lt $h; $y++) { $bw.Write($zeros, 0, $maskStride) }
  $bw.Flush()
  return $ms.ToArray()
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$frames = @()
foreach ($s in $sizes) {
  $bmp = New-BoltBitmap $s
  if ($s -ge 256) { $data = Get-PngBytes $bmp } else { $data = Get-DibBytes $bmp }
  $frames += ,@($s, $data)
  $bmp.Dispose()
}

$dir = Split-Path -Parent $Out
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
$fs = [System.IO.File]::Create($Out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([int16]0); $bw.Write([int16]1); $bw.Write([int16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
  $s = $f[0]; $data = $f[1]
  $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
  $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
  $bw.Write([byte]0); $bw.Write([byte]0)
  $bw.Write([int16]1); $bw.Write([int16]32)
  $bw.Write([int32]$data.Length); $bw.Write([int32]$offset)
  $offset += $data.Length
}
foreach ($f in $frames) { $bw.Write($f[1], 0, $f[1].Length) }
$bw.Flush(); $bw.Close(); $fs.Close()
Write-Host "Wrote $Out ($((Get-Item $Out).Length) bytes)"
