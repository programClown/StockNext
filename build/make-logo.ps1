Add-Type -AssemblyName System.Drawing
$size = 256
$bmp = New-Object System.Drawing.Bitmap $size, $size
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([System.Drawing.Color]::Transparent)

function RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

$bg = RoundRect 8 8 240 240 52
$bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.Point 0, 0),
    (New-Object System.Drawing.Point 256, 256),
    [System.Drawing.Color]::FromArgb(255, 13, 20, 28),
    [System.Drawing.Color]::FromArgb(255, 8, 12, 18))
$g.FillPath($bgBrush, $bg)
$border = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 34, 48, 63)), 3
$g.DrawPath($border, $bg)

# faint grid
$grid = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(26, 154, 172, 190)), 1
for ($i = 40; $i -lt 230; $i += 30) {
    $g.DrawLine($grid, 22, $i, 234, $i)
}

# candles
$up = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 241, 95, 85))
$down = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 16, 185, 129))
$wick = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(230, 120, 160, 150)), 4

$g.DrawLine($wick, 62, 130, 62, 205); $g.FillRectangle($up, 48, 148, 28, 42)
$g.DrawLine($wick, 108, 104, 108, 186); $g.FillRectangle($down, 94, 126, 28, 34)
$g.DrawLine($wick, 154, 78, 154, 160); $g.FillRectangle($up, 140, 96, 28, 40)
$g.DrawLine($wick, 200, 54, 200, 132); $g.FillRectangle($up, 186, 70, 28, 38)

# rising line
$linePen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 255, 129, 122)), 11
$linePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
$linePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$linePen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
$points = @(
    (New-Object System.Drawing.Point 40, 190),
    (New-Object System.Drawing.Point 84, 152),
    (New-Object System.Drawing.Point 124, 168),
    (New-Object System.Drawing.Point 168, 108),
    (New-Object System.Drawing.Point 210, 62)
)
$g.DrawLines($linePen, $points)

# arrow head
$head = New-Object System.Drawing.Drawing2D.GraphicsPath
$head.AddPolygon(@(
    (New-Object System.Drawing.Point 214, 36),
    (New-Object System.Drawing.Point 222, 78),
    (New-Object System.Drawing.Point 184, 58)
))
$g.FillPath($up, $head)

$out = Join-Path $PSScriptRoot '..\src\StockNext\Assets'
New-Item -ItemType Directory -Path $out -Force | Out-Null
$png = Join-Path $out 'stocknext.png'
$bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)

# ICO with a single PNG-compressed 256x256 image
$pngBytes = [System.IO.File]::ReadAllBytes($png)
$ico = Join-Path $out 'stocknext.ico'
$stream = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter $stream
$writer.Write([UInt16]0); $writer.Write([UInt16]1); $writer.Write([UInt16]1)
$writer.Write([Byte]0); $writer.Write([Byte]0); $writer.Write([Byte]0); $writer.Write([Byte]0)
$writer.Write([UInt16]1); $writer.Write([UInt16]32)
$writer.Write([UInt32]$pngBytes.Length); $writer.Write([UInt32]22)
$writer.Write($pngBytes)
$writer.Flush()
[System.IO.File]::WriteAllBytes($ico, $stream.ToArray())
$writer.Dispose()
$g.Dispose(); $bmp.Dispose()
Write-Output "logo written: $png / $ico"
