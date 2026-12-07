# Redraws icon.ico and logo.png: powershell -File assets\logo.ps1
param([string]$Root = (Split-Path $PSScriptRoot))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$fonts = New-Object System.Drawing.Text.PrivateFontCollection
$fonts.AddFontFile("$Root\fonts\Anton-Regular.ttf")
$fonts.AddFontFile("$Root\fonts\JetBrainsMono-Medium.ttf")
$anton = $fonts.Families | Where-Object Name -like 'Anton*'
$mono = $fonts.Families | Where-Object Name -like 'JetBrains*'

$black = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(11, 11, 11))
$paper = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(237, 233, 225))
$orange = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 91, 31))

# Text as a path, moved and sized so its ink is exactly $height tall at ($x, $y). Returns the width.
function Add-Ink($g, $brush, $text, $family, [single]$x, [single]$y, [single]$height) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddString($text, $family, 0, 100, (New-Object System.Drawing.PointF 0, 0), [System.Drawing.StringFormat]::GenericTypographic)
    $box = $path.GetBounds()
    $scale = $height / $box.Height
    $m = New-Object System.Drawing.Drawing2D.Matrix
    $m.Translate($x, $y); $m.Scale($scale, $scale); $m.Translate(-$box.X, -$box.Y)
    $path.Transform($m)
    $g.FillPath($brush, $path)
    $path.Dispose()
    return $box.Width * $scale
}

function New-Canvas($width, $height) {
    $bitmap = New-Object System.Drawing.Bitmap $width, $height
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'Half'
    return $bitmap, $g
}

# The mark: black tile, orange top bar, G and a square period. Edges snap to pixels so 16 px stays sharp.
function Add-Mark($g, [int]$x0, [int]$y0, [int]$size) {
    $g.FillRectangle($black, $x0, $y0, $size, $size)
    $bar = [Math]::Max(2, [int][Math]::Round($size * 0.08))
    $g.FillRectangle($orange, $x0, $y0, $size, $bar)

    if ($size -le 20) {
        # Too small for the font (the G reads as a D), so these are drawn pixel by pixel.
        $o = ($size - 16) / 2
        foreach ($r in @((2,4,7,2), (2,4,2,10), (2,12,7,2), (7,8,2,6), (5,8,4,2))) {
            $g.FillRectangle($paper, $x0 + $o + $r[0], $y0 + $o + $r[1], $r[2], $r[3])
        }
        $g.FillRectangle($orange, $x0 + $o + 11, $y0 + $o + 11, 3, 3)
        return
    }

    $cap = [int][Math]::Round($size * 0.64)
    $dot = [Math]::Max(2, [int][Math]::Round($size * 0.16))
    $gap = [Math]::Max(1, [int][Math]::Round($size * 0.05))
    $top = $y0 + $bar + [int][Math]::Floor(($size - $bar - $cap) / 2)

    $probe = New-Object System.Drawing.Drawing2D.GraphicsPath
    $probe.AddString('G', $anton, 0, 100, (New-Object System.Drawing.PointF 0, 0), [System.Drawing.StringFormat]::GenericTypographic)
    $wide = $probe.GetBounds().Width * $cap / $probe.GetBounds().Height
    $left = $x0 + [int][Math]::Round(($size - $wide - $gap - $dot) / 2)

    $null = Add-Ink $g $paper 'G' $anton $left $top $cap
    $g.FillRectangle($orange, [int][Math]::Round($left + $wide + $gap), $top + $cap - $dot, $dot, $dot)
}

New-Item -ItemType Directory -Force "$Root\assets" | Out-Null

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$images = foreach ($size in $sizes) {
    $bitmap, $g = New-Canvas $size $size
    Add-Mark $g 0 0 $size
    $stream = New-Object System.IO.MemoryStream
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    , $stream.ToArray()
}

# .ico: header, one 16-byte entry per image, then the PNG data.
$ico = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $ico
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $side = [byte]($sizes[$i] % 256)
    $w.Write($side); $w.Write($side); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $w.Write([byte[]]$image) }
[System.IO.File]::WriteAllBytes("$Root\assets\icon.ico", $ico.ToArray())

# README banner: the wordmark.
$bitmap, $g = New-Canvas 840 320
$g.Clear($black.Color)
$g.FillRectangle($orange, 0, 0, 840, 10)
$g.TextRenderingHint = 'AntiAliasGridFit'
$wide = Add-Ink $g $paper 'GAMEASSIST' $anton 64 84 128
$g.FillRectangle($orange, [int](64 + $wide + 14), 212 - 28, 28, 28)
$small = New-Object System.Drawing.Font $mono, 24, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
$muted = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(214, 209, 199))
$g.DrawString('FPS AND HARDWARE OVERLAY FOR WINDOWS', $small, $muted, 60, 232)
$bitmap.Save("$Root\assets\logo.png", [System.Drawing.Imaging.ImageFormat]::Png)
