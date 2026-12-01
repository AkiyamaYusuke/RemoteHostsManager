$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $here
$assets = Join-Path $root 'assets'
New-Item -ItemType Directory -Force -Path $assets | Out-Null
$icoPath = Join-Path $assets 'app.ico'

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$frames = New-Object System.Collections.ArrayList

function New-IcoFrame([System.Drawing.Bitmap]$bmp, [int]$size) {
    $rect = New-Object System.Drawing.Rectangle(0, 0, $size, $size)
    $bd = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stride = [Math]::Abs($bd.Stride)
    $topDown = $bd.Stride -gt 0
    $pixels = New-Object byte[] ($stride * $size)
    [System.Runtime.InteropServices.Marshal]::Copy($bd.Scan0, $pixels, 0, $pixels.Length)
    $bmp.UnlockBits($bd)

    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)

    # BITMAPINFOHEADER (biHeight = 2*size: XOR + AND)
    $bw.Write([UInt32]40)
    $bw.Write([Int32]$size)
    $bw.Write([Int32]($size * 2))
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]0)
    $bw.Write([UInt32]($size * $size * 4))
    $bw.Write([Int32]0)
    $bw.Write([Int32]0)
    $bw.Write([UInt32]0)
    $bw.Write([UInt32]0)

    # XOR 像素，自下而上
    for ($imgY = $size - 1; $imgY -ge 0; $imgY--) {
        if ($topDown) { $memRow = $imgY } else { $memRow = $size - 1 - $imgY }
        $bw.Write($pixels, $memRow * $stride, $size * 4)
    }

    # AND 掩码：32bpp 用全 0，行按 4 字节对齐
    $maskRow = [int]([Math]::Ceiling($size / 32.0) * 4)
    $mask = New-Object byte[] ($maskRow * $size)
    $bw.Write($mask)

    $bw.Flush()
    $data = $ms.ToArray()
    $bw.Close()
    $ms.Close()
    return ,$data
}

foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $g.Clear([System.Drawing.Color]::Transparent)

    $r = [Math]::Max(2, [int]($s * 0.22))
    $d = $r * 2
    $rect = New-Object System.Drawing.Rectangle(0, 0, $s, $s)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $d, $d, 180, 90)
    $path.AddArc($s - $d, 0, $d, $d, 270, 90)
    $path.AddArc($s - $d, $s - $d, $d, $d, 0, 90)
    $path.AddArc(0, $s - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $rect,
        [System.Drawing.Color]::FromArgb(59, 130, 246),
        [System.Drawing.Color]::FromArgb(49, 46, 129),
        45.0)
    $g.FillPath($brush, $path)

    $fontPx = [float]($s * 0.56)
    $font = New-Object System.Drawing.Font('Segoe UI', $fontPx,
        [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $fmt = New-Object System.Drawing.StringFormat
    $fmt.Alignment = [System.Drawing.StringAlignment]::Center
    $fmt.LineAlignment = [System.Drawing.StringAlignment]::Center
    $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $g.DrawString('H', $font, $white, (New-Object System.Drawing.RectangleF(0, 0, $s, $s)), $fmt)

    if ($s -ge 24) {
        $dot = [float]($s * 0.20)
        $dx = [float]($s * 0.68)
        $dy = [float]($s * 0.68)
        $green = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(34, 197, 94))
        $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White,
            [float]([Math]::Max(1, $s * 0.035)))
        $g.FillEllipse($green, $dx, $dy, $dot, $dot)
        $g.DrawEllipse($pen, $dx, $dy, $dot, $dot)
    }

    $g.Dispose()
    $data = New-IcoFrame $bmp $s
    $bmp.Dispose()
    [void]$frames.Add([pscustomobject]@{ Size = $s; Data = $data })
}

$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$frames.Count)

$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    if ($f.Size -ge 256) { $w = [byte]0 } else { $w = [byte]$f.Size }
    $bw.Write($w)
    $bw.Write($w)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$f.Data.Length)
    $bw.Write([UInt32]$offset)
    $offset += $f.Data.Length
}
foreach ($f in $frames) { $bw.Write($f.Data) }

$bw.Close()
$fs.Close()

Write-Output "icon: $icoPath"
