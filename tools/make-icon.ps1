# Draws the SpaceShift app icon (three usage bars on a light tile) and writes
# AppIcon.ico (16-256 px) and AppLogo.png (256 px) to the given folder.
# Every size is drawn at its own pixel size and snapped to whole pixels, so the
# small taskbar sizes stay sharp instead of being scaled down from a big image.
param([string]$OutDir = (Join-Path $PSScriptRoot "..\src\FilesSave.App\Assets"))
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $OutDir | Out-Null

function Round-Px([double]$v) { [Math]::Floor($v + 0.5) }
function Color-Hex([string]$hex) { [System.Drawing.ColorTranslator]::FromHtml($hex) }

function New-RoundRect([double]$x, [double]$y, [double]$w, [double]$h, [double]$r, [bool]$roundLeft = $true, [bool]$roundRight = $true) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    if ($roundLeft) { $p.AddArc($x, $y, $d, $d, 180, 90) } else { $p.AddLine($x, $y, $x, $y) }
    if ($roundRight) {
        $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
        $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    } else {
        $p.AddLine($x + $w, $y, $x + $w, $y + $h)
    }
    if ($roundLeft) { $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90) } else { $p.AddLine($x, $y + $h, $x, $y + $h) }
    $p.CloseFigure()
    return $p
}

# Bars on the 64-unit grid: each row is a list of [from, to, colour] segments
# drawn over a grey track that runs from 12 to 52.
$blue = "#2563EB"; $purple = "#8B5CF6"; $teal = "#14B8A6"
$rows = @(
    @(@(12, 32, $blue), @(32, 40, $purple), @(40, 43, $teal)),
    @(@(12, 24, $blue), @(24, 29, $purple)),
    @(@(12, 39, $blue), @(39, 45, $purple), @(45, 47, $teal))
)

function New-Logo([int]$size) {
    $s = $size / 64.0
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
    $g.Clear([System.Drawing.Color]::Transparent)

    # Tile: a 2-unit grey border around a near-white fill.
    $outer0 = Round-Px (4 * $s); $outer1 = Round-Px (60 * $s)
    $border = [Math]::Max(1, (Round-Px (2 * $s)))
    $g.FillPath((New-Object System.Drawing.SolidBrush (Color-Hex "#E2E8F0")),
        (New-RoundRect $outer0 $outer0 ($outer1 - $outer0) ($outer1 - $outer0) (15 * $s)))
    $inner0 = $outer0 + $border; $inner1 = $outer1 - $border
    $g.FillPath((New-Object System.Drawing.SolidBrush (Color-Hex "#F8FAFC")),
        (New-RoundRect $inner0 $inner0 ($inner1 - $inner0) ($inner1 - $inner0) ([Math]::Max(1, 13 * $s))))

    # Three bars, centred, with whole-pixel heights and gaps.
    $h = [Math]::Max(2, [Math]::Floor(8 * $s + 0.25))
    $gap = [Math]::Max(1, (Round-Px (5 * $s)))
    $top = Round-Px (32 * $s - (3 * $h + 2 * $gap) / 2.0)
    $x0 = Round-Px (12 * $s); $x1 = Round-Px (52 * $s)
    $r = $h / 2.0
    for ($i = 0; $i -lt 3; $i++) {
        $y = $top + $i * ($h + $gap)
        $g.FillPath((New-Object System.Drawing.SolidBrush (Color-Hex "#E2E8F0")), (New-RoundRect $x0 $y ($x1 - $x0) $h $r))
        foreach ($seg in $rows[$i]) {
            $a = Round-Px ($seg[0] * $s); $b = [Math]::Max($a + 1, (Round-Px ($seg[1] * $s)))
            $brush = New-Object System.Drawing.SolidBrush (Color-Hex $seg[2])
            if ($seg[0] -eq 12) {
                $g.FillPath($brush, (New-RoundRect $a $y ($b - $a) $h $r $true $false))
            } else {
                $g.FillRectangle($brush, [single]$a, [single]$y, [single]($b - $a), [single]$h)
            }
        }
    }
    $g.Dispose()
    return $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$pngs = @()
foreach ($size in $sizes) {
    $bmp = New-Logo $size
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , @($size, $ms.ToArray())
    if ($size -eq 256) { $bmp.Save((Join-Path $OutDir "AppLogo.png"), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
}

# ICO with PNG-compressed entries.
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$pngs.Count)
$offset = 6 + 16 * $pngs.Count
foreach ($p in $pngs) {
    $size = $p[0]; $data = $p[1]
    $dim = if ($size -ge 256) { 0 } else { $size }
    $w.Write([Byte]$dim); $w.Write([Byte]$dim); $w.Write([Byte]0); $w.Write([Byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$data.Length); $w.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($p in $pngs) { $w.Write($p[1]) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $OutDir "AppIcon.ico"), $out.ToArray())
"Wrote AppIcon.ico and AppLogo.png to $OutDir"
