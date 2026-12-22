# Generates assets\icon.ico (multi-size: 16/24/32/48/64/128 as 32bpp DIB, 256 as PNG)
param([string]$Out = (Join-Path $PSScriptRoot "..\assets\icon.ico"))
Add-Type -AssemblyName System.Drawing

function New-BoltBitmap([int]$S) {
  $bmp = New-Object System.Drawing.Bitmap $S, $S, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
  $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
  $g.Clear([System.Drawing.Color]::Transparent)
  $k = $S / 256.0

  # rounded square background with diagonal gradient
  $r = 58.0 * $k
  $path = New-Object System.Drawing.Drawing2D.GraphicsPath
  $d = $r * 2
  $path.AddArc(0, 0, $d, $d, 180, 90)
  $path.AddArc($S - $d, 0, $d, $d, 270, 90)
  $path.AddArc($S - $d, $S - $d, $d, $d, 0, 90)
  $path.AddArc(0, $S - $d, $d, $d, 90, 90)
  $path.CloseFigure()
  $rect = New-Object System.Drawing.RectangleF 0, 0, $S, $S
  $c1 = [System.Drawing.Color]::FromArgb(255, 22, 62, 64)
  $c2 = [System.Drawing.Color]::FromArgb(255, 6, 15, 21)
  $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $c1, $c2, 60.0
  $g.FillPath($bg, $path)

  # mint glow inside
  $glowPath = New-Object System.Drawing.Drawing2D.GraphicsPath
  $glowPath.AddEllipse((44 * $k), (40 * $k), (168 * $k), (168 * $k))
  $gp = New-Object System.Drawing.Drawing2D.PathGradientBrush $glowPath
  $gp.CenterColor = [System.Drawing.Color]::FromArgb(150, 52, 227, 196)
  $gp.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 52, 227, 196))
  $g.FillPath($gp, $glowPath)

  # top gloss
  $glossPath = New-Object System.Drawing.Drawing2D.GraphicsPath
  $glossPath.AddEllipse((-40 * $k), (-150 * $k), (336 * $k), (210 * $k))
  $gb = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(26, 255, 255, 255))
  $g.FillPath($gb, $glossPath)

  # bolt
  $pts = @(
    @(154, 24), @(60, 140), @(116, 140), @(98, 234), @(200, 108), @(142, 108)
  )
  $poly = New-Object 'System.Drawing.PointF[]' 6
  for ($i = 0; $i -lt 6; $i++) {
    $poly[$i] = New-Object System.Drawing.PointF ([float]($pts[$i][0] * $k)), ([float]($pts[$i][1] * $k))
  }
  $b1 = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
  $b2 = [System.Drawing.Color]::FromArgb(255, 176, 255, 232)
  $bb = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.RectangleF 0, 0, $S, $S), $b1, $b2, 90.0
  $g.FillPolygon($bb, $poly)

  # hairline highlight border
  $penW = [Math]::Max(1.0, 5.0 * $k)
  $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(70, 255, 255, 255)), ([float]$penW)
  $inset = $penW / 2
  $bp = New-Object System.Drawing.Drawing2D.GraphicsPath
  $rr = [Math]::Max(1.0, $r - $inset)
  $dd = $rr * 2
  $x0 = $inset; $y0 = $inset; $x1 = $S - $inset; $y1 = $S - $inset
  $bp.AddArc($x0, $y0, $dd, $dd, 180, 90)
  $bp.AddArc($x1 - $dd, $y0, $dd, $dd, 270, 90)
  $bp.AddArc($x1 - $dd, $y1 - $dd, $dd, $dd, 0, 90)
  $bp.AddArc($x0, $y1 - $dd, $dd, $dd, 90, 90)
  $bp.CloseFigure()
  $g.DrawPath($pen, $bp)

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
