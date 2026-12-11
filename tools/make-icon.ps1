# Generates Assets\app.ico (clipboard with pencil) using System.Drawing.
param([string]$Out)
Add-Type -AssemblyName System.Drawing

function New-IconBitmap([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $f = $s / 32.0
    # clipboard body
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $r = [single](3 * $f); $x = [single](5 * $f); $y = [single](4 * $f); $w = [single](20 * $f); $h = [single](26 * $f)
    $path.AddArc($x, $y, $r * 2, $r * 2, 180, 90)
    $path.AddArc($x + $w - $r * 2, $y, $r * 2, $r * 2, 270, 90)
    $path.AddArc($x + $w - $r * 2, $y + $h - $r * 2, $r * 2, $r * 2, 0, 90)
    $path.AddArc($x, $y + $h - $r * 2, $r * 2, $r * 2, 90, 90)
    $path.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 37, 99, 235))), $path)
    # paper
    $g.FillRectangle([System.Drawing.Brushes]::White, [single](8 * $f), [single](8 * $f), [single](14 * $f), [single](19 * $f))
    # clip
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 30, 41, 59))), [single](10 * $f), [single](2.5 * $f), [single](10 * $f), [single](4 * $f))
    # lines
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 148, 163, 184)), ([single][Math]::Max(1, 1.4 * $f))
    foreach ($ly in 12, 16, 20) { $g.DrawLine($pen, [single](10 * $f), [single]($ly * $f), [single](20 * $f), [single]($ly * $f)) }
    # pencil
    $g.TranslateTransform([single](24 * $f), [single](20 * $f))
    $g.RotateTransform(45)
    $g.FillRectangle((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 234, 179, 8))), [single](-2.2 * $f), [single](-10 * $f), [single](4.4 * $f), [single](13 * $f))
    $tip = @(
        (New-Object System.Drawing.PointF ([single](-2.2 * $f)), ([single](3 * $f))),
        (New-Object System.Drawing.PointF ([single](2.2 * $f)), ([single](3 * $f))),
        (New-Object System.Drawing.PointF 0, ([single](7 * $f)))
    )
    $g.FillPolygon((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 30, 41, 59))), $tip)
    $g.Dispose()
    return $bmp
}

$sizes = 16, 24, 32, 48, 64, 256
$pngs = foreach ($s in $sizes) {
    $b = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $b.Dispose()
    , $ms.ToArray()
}
$fs = [System.IO.File]::Create($Out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = $pngs[$i]
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$d.Length); $bw.Write([UInt32]$offset)
    $offset += $d.Length
}
foreach ($d in $pngs) { $bw.Write($d) }
$bw.Close()
