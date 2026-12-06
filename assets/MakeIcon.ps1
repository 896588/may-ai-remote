# Renders app-icon.svg's shapes with System.Drawing and packs app.ico (16-256 px, PNG entries).
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
function Round([Drawing.Drawing2D.GraphicsPath]$p,[single]$x,[single]$y,[single]$w,[single]$h,[single]$r){
    $d=2*$r; $p.AddArc($x,$y,$d,$d,180,90); $p.AddArc($x+$w-$d,$y,$d,$d,270,90)
    $p.AddArc($x+$w-$d,$y+$h-$d,$d,$d,0,90); $p.AddArc($x,$y+$h-$d,$d,$d,90,90); $p.CloseFigure()
}
$sizes=16,24,32,48,64,128,256
$frames=@()
foreach($size in $sizes){
    $bmp=New-Object Drawing.Bitmap $size,$size,([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g=[Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode='AntiAlias'; $g.PixelOffsetMode='HighQuality'
    $g.ScaleTransform($size/256,$size/256)
    $bg=New-Object Drawing.Drawing2D.GraphicsPath; Round $bg 8 8 240 240 52
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(8,104,110))),$bg)
    $width=if($size -le 24){22}else{16}
    $white=New-Object Drawing.Pen ([Drawing.Color]::White),$width
    $white.StartCap='Round'; $white.EndCap='Round'; $white.LineJoin='Round'
    $screen=New-Object Drawing.Drawing2D.GraphicsPath; Round $screen 44 58 168 112 14
    $g.DrawPath($white,$screen)
    $g.DrawLine($white,100,206,156,206)
    $accent=New-Object Drawing.Pen ([Drawing.Color]::FromArgb(127,227,214)),$width
    $accent.StartCap='Round'; $accent.EndCap='Round'; $accent.LineJoin='Round'
    $g.DrawLines($accent,[Drawing.PointF[]]@((New-Object Drawing.PointF 112,92),(New-Object Drawing.PointF 144,114),(New-Object Drawing.PointF 112,136)))
    $g.Dispose()
    $ms=New-Object IO.MemoryStream
    if($size -ge 256){ $bmp.Save($ms,[Drawing.Imaging.ImageFormat]::Png) }
    else {
        # Classic 32-bit DIB entry (BITMAPINFOHEADER + bottom-up BGRA + AND mask) for every icon reader.
        $bw=New-Object IO.BinaryWriter $ms
        $mask=[int]([Math]::Ceiling($size/32.0)*4)
        $bw.Write([uint32]40); $bw.Write([int32]$size); $bw.Write([int32]($size*2)); $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]0); $bw.Write([uint32]($size*$size*4+$mask*$size)); $bw.Write([int32]0); $bw.Write([int32]0); $bw.Write([uint32]0); $bw.Write([uint32]0)
        for($y=$size-1;$y -ge 0;$y--){ for($x=0;$x -lt $size;$x++){ $c=$bmp.GetPixel($x,$y); $bw.Write([byte]$c.B); $bw.Write([byte]$c.G); $bw.Write([byte]$c.R); $bw.Write([byte]$c.A) } }
        $bw.Write((New-Object byte[] ($mask*$size)))
        $bw.Flush()
    }
    $bmp.Dispose()
    $frames+=,($ms.ToArray())
}
$out=New-Object IO.MemoryStream; $w=New-Object IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset=6+16*$sizes.Count
for($i=0;$i -lt $sizes.Count;$i++){
    $s=$sizes[$i]; $b=if($s -ge 256){0}else{$s}
    $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$frames[$i].Length); $w.Write([uint32]$offset)
    $offset+=$frames[$i].Length
}
foreach($f in $frames){$w.Write($f)}
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'app.ico'),$out.ToArray())
Write-Output "app.ico: $($sizes -join ', ') px"
