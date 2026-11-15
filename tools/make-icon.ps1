# Generates Assets\flashnotes.ico (multi-size, PNG payload) from code.
# White background, black lightning bolt - deliberately monochrome.
# Usage:  powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
Add-Type -AssemblyName System.Drawing

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$assets = Join-Path $root 'Assets'
if (-not (Test-Path $assets)) { New-Item -ItemType Directory -Path $assets | Out-Null }
$target = Join-Path $assets 'flashnotes.ico'

function New-RoundedPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$radius) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $radius * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-MasterBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $inset = [single]([math]::Max(1, $size * 0.02))
    $shell = New-RoundedPath $inset $inset ($size - 2 * $inset) ($size - 2 * $inset) ([single]($size * 0.2))

    $bgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $g.FillPath($bgBrush, $shell)

    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 221, 221, 221), [single]([math]::Max(1.0, $size * 0.018)))
    $g.DrawPath($borderPen, $shell)

    # Lightning bolt polygon in normalized coordinates
    $bolt = @(
        @(0.605, 0.075), @(0.280, 0.560), @(0.462, 0.560),
        @(0.396, 0.925), @(0.735, 0.436), @(0.548, 0.436)
    )
    $pts = foreach ($p in $bolt) {
        New-Object System.Drawing.PointF([single]($p[0] * $size), [single]($p[1] * $size))
    }
    $boltBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 17, 17, 17))
    $g.FillPolygon($boltBrush, [System.Drawing.PointF[]]$pts)

    $boltBrush.Dispose(); $borderPen.Dispose(); $bgBrush.Dispose(); $shell.Dispose(); $g.Dispose()
    return $bmp
}

function Get-PngBytes([System.Drawing.Bitmap]$master, [int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($master, (New-Object System.Drawing.Rectangle(0, 0, $size, $size)))
    $g.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return $ms.ToArray()
}

$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$master = New-MasterBitmap 256
$images = foreach ($s in $sizes) { ,@($s, (Get-PngBytes $master $s)) }
$master.Dispose()

$fs = [System.IO.File]::Create($target)
$bw = New-Object System.IO.BinaryWriter($fs)
try {
    $bw.Write([uint16]0)                  # reserved
    $bw.Write([uint16]1)                  # type = icon
    $bw.Write([uint16]$images.Count)

    $offset = 6 + (16 * $images.Count)
    foreach ($img in $images) {
        $size = [int]$img[0]
        $data = [byte[]]$img[1]
        $bw.Write([byte]($(if ($size -ge 256) { 0 } else { $size })))  # width
        $bw.Write([byte]($(if ($size -ge 256) { 0 } else { $size })))  # height
        $bw.Write([byte]0)                # palette count
        $bw.Write([byte]0)                # reserved
        $bw.Write([uint16]1)              # color planes
        $bw.Write([uint16]32)             # bits per pixel
        $bw.Write([uint32]$data.Length)
        $bw.Write([uint32]$offset)
        $offset += $data.Length
    }
    foreach ($img in $images) { $bw.Write([byte[]]$img[1]) }
}
finally {
    $bw.Dispose()
    $fs.Dispose()
}

Write-Output "geschrieben: $target ($((Get-Item $target).Length) Bytes, $($images.Count) Groessen)"
