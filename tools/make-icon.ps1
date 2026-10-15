<#
.SYNOPSIS
  Draws Stagecraft's application icon and writes a PNG-compressed multi-size ICO.
.EXAMPLE
  .\tools\make-icon.ps1            # writes assets/icon/stagecraft.ico
#>
param([string] $Out = (Join-Path $PSScriptRoot '..\assets\icon\stagecraft.ico'))

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-RoundedPath([float] $x, [float] $y, [float] $w, [float] $h, [float] $r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    $p
}

function New-IconPng([int] $size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = [float] $size
    $pad = $s * 0.04
    $bg = New-RoundedPath $pad $pad ($s - 2 * $pad) ($s - 2 * $pad) ($s * 0.22)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(0, 0)), (New-Object System.Drawing.PointF($s, $s)),
        [System.Drawing.Color]::FromArgb(255, 0x7C, 0x5C, 0xFF), [System.Drawing.Color]::FromArgb(255, 0x2E, 0x6B, 0xFF))
    $g.FillPath($brush, $bg)

    # Play triangle (slightly rounded by a round-join pen).
    $white = [System.Drawing.Color]::White
    $tri = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF(($s * 0.33), ($s * 0.26))),
        (New-Object System.Drawing.PointF(($s * 0.33), ($s * 0.70))),
        (New-Object System.Drawing.PointF(($s * 0.70), ($s * 0.48))))
    $pen = New-Object System.Drawing.Pen($white, [float]($s * 0.06))
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.FillPolygon((New-Object System.Drawing.SolidBrush($white)), $tri)
    $g.DrawPolygon($pen, $tri)

    # Small arrow cursor, lower right, with a violet outline so it separates from the triangle.
    if ($size -ge 32) {
        $ox = $s * 0.62; $oy = $s * 0.58; $k = $s * 0.30
        $cur = [System.Drawing.PointF[]]@(
            (New-Object System.Drawing.PointF($ox, $oy)),
            (New-Object System.Drawing.PointF($ox, ($oy + $k))),
            (New-Object System.Drawing.PointF(($ox + $k * 0.27), ($oy + $k * 0.74))),
            (New-Object System.Drawing.PointF(($ox + $k * 0.45), ($oy + $k * 1.0))),
            (New-Object System.Drawing.PointF(($ox + $k * 0.58), ($oy + $k * 0.92))),
            (New-Object System.Drawing.PointF(($ox + $k * 0.42), ($oy + $k * 0.67))),
            (New-Object System.Drawing.PointF(($ox + $k * 0.75), ($oy + $k * 0.67))))
        $outline = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 0x3A, 0x2A, 0x9E), [float]([Math]::Max(1, $s * 0.025)))
        $outline.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
        $g.FillPolygon((New-Object System.Drawing.SolidBrush($white)), $cur)
        $g.DrawPolygon($outline, $cur)
    }
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    , $ms.ToArray()
}

$sizes = @(256, 64, 48, 32, 16)
$images = @($sizes | ForEach-Object { , (New-IconPng $_) })
$fs = [System.IO.File]::Create([System.IO.Path]::GetFullPath($Out))
$w = New-Object System.IO.BinaryWriter($fs)
try {
    $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
        $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([uint16]1); $w.Write([uint16]32)
        $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
        $offset += $images[$i].Length
    }
    foreach ($img in $images) { $w.Write([byte[]]$img) }
} finally { $w.Dispose() }
Write-Host "Wrote $Out"
