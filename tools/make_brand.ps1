# Draws StormKeeper's branding: src\app.ico, and branding\ (the icon, the mark, the logo, the README's banner, and the picture
# GitHub shows with a link). Run it again only to change them. The bolt, colours and heavy lettering are StormAmp's; the bolt
# is the K's upper arm, as it cuts through StormAmp's S. "-dark" is for a light background. Needs Windows' Impact font.
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = "$root\branding"; New-Item -ItemType Directory -Force $out | Out-Null
$orange = [Drawing.Color]::FromArgb(0xE5, 0xA0, 0x0D); $ink = [Drawing.Color]::FromArgb(0x1C, 0x1A, 0x16); $white = [Drawing.Color]::White
$faint = [Drawing.Color]::FromArgb(0xB4, 0xB1, 0xA8)

function Points($a) { $r = [Drawing.PointF[]]::new($a.Count / 2); for ($i = 0; $i -lt $r.Count; $i++) { $r[$i] = [Drawing.PointF]::new($a[2 * $i], $a[2 * $i + 1]) }; , $r }
$bolt = Points 697, 143, 850, 145, 685, 385, 838, 382, 374, 880, 572, 526, 462, 533
$stem = Points 174, 143, 386, 143, 386, 850, 174, 850
$leg = Points 668, 462, 872, 850, 632, 850, 500, 610

function Canvas($w, $h) { $b = [Drawing.Bitmap]::new([int]$w, [int]$h); $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.InterpolationMode = 'HighQualityBicubic'; $b, $g }

# The mark in its own 1024 square, see-through, the gap beside the bolt too (so drawn large, then made smaller).
function Mark($size, $letters, $gap) {
    $big = [Math]::Max(1024, $size * 4)
    $b, $g = Canvas $big $big
    $g.ScaleTransform($big / 1024, $big / 1024)
    $l = [Drawing.SolidBrush]::new($letters); $g.FillPolygon($l, $stem); $g.FillPolygon($l, $leg)
    $g.CompositingMode = 'SourceCopy'
    $pen = [Drawing.Pen]::new([Drawing.Color]::FromArgb(0, $letters), $gap); $pen.MiterLimit = 3; $g.DrawPolygon($pen, $bolt)
    $g.CompositingMode = 'SourceOver'
    $g.FillPolygon([Drawing.SolidBrush]::new($orange), $bolt)
    $g.Dispose()
    $s, $g = Canvas $size $size
    $g.DrawImage($b, 0, 0, [int]$size, [int]$size); $g.Dispose(); $b.Dispose()
    $s
}

function Icon($size) {
    $b, $g = Canvas $size $size
    $small = $size -le 32
    $e = $size / 1024; $d = 400 * $e; $far = $size - $d
    $p = [Drawing.Drawing2D.GraphicsPath]::new(); $p.AddArc(0, 0, $d, $d, 180, 90); $p.AddArc($far, 0, $d, $d, 270, 90); $p.AddArc($far, $far, $d, $d, 0, 90); $p.AddArc(0, $far, $d, $d, 90, 90); $p.CloseFigure()
    $g.FillPath([Drawing.SolidBrush]::new($ink), $p)
    # (in the tray it's drawn larger, with a wider gap, or the shapes run together)
    $m = Mark 1024 $white $(if ($small) { 92 } else { 64 })
    $w = $size * $(if ($small) { 1.14 } else { 1 }); $at = ($size - $w) / 2
    $g.DrawImage($m, [Drawing.RectangleF]::new($at, $at, $w, $w)); $m.Dispose(); $g.Dispose()
    $b
}

# STORM in one colour and KEEPER in orange, as STORMAMP is. Returns how wide it is.
function Word($g, $x, $y, $height, $first, [switch]$Measure) {
    $f = [Drawing.FontFamily]::new('Impact')
    foreach ($c in 'STORMKEEPER'.ToCharArray()) {
        $p = [Drawing.Drawing2D.GraphicsPath]::new()
        $p.AddString([string]$c, $f, 0, 1000, [Drawing.PointF]::new(0, 0), [Drawing.StringFormat]::GenericTypographic)
        $r = $p.GetBounds()
        if (-not $scale) { $q = [Drawing.Drawing2D.GraphicsPath]::new(); $q.AddString('E', $f, 0, 1000, [Drawing.PointF]::new(0, 0), [Drawing.StringFormat]::GenericTypographic); $cap = $q.GetBounds(); $scale = $height / $cap.Height; $n = 0; $x0 = $x }
        if (-not $Measure) {
            $m = [Drawing.Drawing2D.Matrix]::new(); $m.Translate($x, $y); $m.Scale($scale, $scale); $m.Translate(-$r.X, -$cap.Y); $p.Transform($m)
            $g.FillPath([Drawing.SolidBrush]::new($(if ($n -lt 5) { $first } else { $orange })), $p)
        }
        $x += $r.Width * $scale + $height * 0.085; $n++
    }
    $x - $x0 - $height * 0.085
}

function Save($b, $name) { $b.Save("$out\$name", [Drawing.Imaging.ImageFormat]::Png); $b.Dispose() }

Save (Icon 1024) 'stormkeeper-icon-1024.png'
foreach ($v in @{ end = ''; ink = $white }, @{ end = '-dark'; ink = $ink }) {
    Save (Mark 1024 $v.ink 64) "stormkeeper-mark$($v.end).png"
    $b, $g = Canvas 1200 860
    $m = Mark 640 $v.ink 64; $g.DrawImage($m, 280, 0, 640, 640); $m.Dispose()
    $w = Word $g 0 0 150 $v.ink -Measure
    [void](Word $g ((1200 - $w) / 2) 650 150 $v.ink); $g.Dispose()
    Save $b "stormkeeper-logo$($v.end).png"
}

function Banner($w, $h, $mark, $letters, $name) {
    $line = 'Backups and clear stereo sound for Plex Media Server'
    $b, $g = Canvas $w $h
    $g.Clear($ink); $g.TextRenderingHint = 'AntiAliasGridFit'
    $wide = Word $g 0 0 $letters $white -Measure
    $f = [Drawing.Font]::new('Segoe UI', [single]($letters * 0.33), [Drawing.FontStyle]::Regular, [Drawing.GraphicsUnit]::Pixel)
    # (as wide as the name; and the mark is 70% of its square, from 17% in)
    $f = [Drawing.Font]::new($f.FontFamily, [single]($f.Size * 0.985 * $wide / $g.MeasureString($line, $f, 9999, [Drawing.StringFormat]::GenericTypographic).Width), $f.Style, $f.Unit)
    $gap = $mark * 0.16; $x = ($w - 0.70 * $mark - $gap - $wide) / 2; $at = $x + 0.70 * $mark + $gap
    $m = Mark $mark $white 64; $g.DrawImage($m, [int]($x - 0.17 * $mark), [int](($h - $mark) / 2), $mark, $mark); $m.Dispose()
    $y = ($h - $letters * 1.62) / 2
    [void](Word $g $at $y $letters $white)
    $g.DrawString($line, $f, [Drawing.SolidBrush]::new($faint), [single]$at, [single]($y + $letters * 1.2), [Drawing.StringFormat]::GenericTypographic); $g.Dispose()
    Save $b $name
}
Banner 1280 320 260 118 'stormkeeper-banner.png'
Banner 1280 640 330 124 'stormkeeper-social.png'

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = foreach ($s in $sizes) { $b = Icon $s; $m = [IO.MemoryStream]::new(); $b.Save($m, [Drawing.Imaging.ImageFormat]::Png); $b.Dispose(); , $m.ToArray() }
$o = [IO.MemoryStream]::new(); $w = [IO.BinaryWriter]::new($o); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$at = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) { $n = $sizes[$i] % 256; $w.Write([byte]$n); $w.Write([byte]$n); $w.Write([byte]0); $w.Write([byte]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$at); $at += $pngs[$i].Length }
foreach ($p in $pngs) { $w.Write([byte[]]$p) }
[IO.File]::WriteAllBytes("$root\src\app.ico", $o.ToArray())
