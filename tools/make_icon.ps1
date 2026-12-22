# Draws src\app.ico. Run it again only to change the picture.
Add-Type -AssemblyName System.Drawing
$sizes = 16,20,24,32,40,48,64,128,256
function RR($x,$y,$w,$h,$r){ $p=[Drawing.Drawing2D.GraphicsPath]::new(); $d=2*$r; $p.AddArc($x,$y,$d,$d,180,90); $p.AddArc($x+$w-$d,$y,$d,$d,270,90); $p.AddArc($x+$w-$d,$y+$h-$d,$d,$d,0,90); $p.AddArc($x,$y+$h-$d,$d,$d,90,90); $p.CloseFigure(); ,$p }
function Br($r,$g,$b){ [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(255,$r,$g,$b)) }
$pngs = foreach($s in $sizes){
  $bmp=[Drawing.Bitmap]::new($s,$s); $g=[Drawing.Graphics]::FromImage($bmp); $g.SmoothingMode='AntiAlias'; $g.ScaleTransform($s/1024,$s/1024)
  $g.FillPath((Br 31 36 44),(RR 16 16 992 992 200))
  $g.FillPath((Br 236 170 38),(RR 442 150 140 330 30))
  $g.FillPolygon((Br 236 170 38),[Drawing.PointF[]]@([Drawing.PointF]::new(280,420),[Drawing.PointF]::new(744,420),[Drawing.PointF]::new(512,650)))
  $g.FillPath((Br 226 231 238),(RR 180 690 664 170 60))
  $g.FillEllipse((Br 38 160 90),690,735,80,80)
  $m=[IO.MemoryStream]::new(); $bmp.Save($m,'Png'); $g.Dispose(); $bmp.Dispose(); ,$m.ToArray()
}
$o=[IO.MemoryStream]::new(); $w=[IO.BinaryWriter]::new($o); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$at=6+16*$sizes.Count
for($i=0;$i -lt $sizes.Count;$i++){ $n=$sizes[$i]%256; $w.Write([byte]$n);$w.Write([byte]$n);$w.Write([byte]0);$w.Write([byte]0);$w.Write([uint16]1);$w.Write([uint16]32);$w.Write([uint32]$pngs[$i].Length);$w.Write([uint32]$at); $at+=$pngs[$i].Length }
foreach($p in $pngs){ $w.Write([byte[]]$p) }
[IO.File]::WriteAllBytes("$PSScriptRoot\..\src\app.ico",$o.ToArray())
