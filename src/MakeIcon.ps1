Add-Type -AssemblyName System.Drawing
$sizes = @(16,24,32,48,64,128,256)
$images = @()
foreach ($n in $sizes) {
    $bitmap = [Drawing.Bitmap]::new($n,$n)
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.ScaleTransform($n/64.0,$n/64.0)
    $bg = [Drawing.Drawing2D.GraphicsPath]::new()
    $bg.AddArc(1,1,28,28,180,90)
    $bg.AddArc(35,1,28,28,270,90)
    $bg.AddArc(35,35,28,28,0,90)
    $bg.AddArc(1,35,28,28,90,90)
    $bg.CloseFigure()
    $brush = [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,0,64,64),[Drawing.Color]::FromArgb(19,164,138),[Drawing.Color]::FromArgb(5,100,94),45.0)
    $g.FillPath($brush,$bg)
    $pen = [Drawing.Pen]::new([Drawing.Color]::White,4)
    $pen.StartCap = $pen.EndCap = [Drawing.Drawing2D.LineCap]::Round
    $g.TranslateTransform(32,32)
    foreach ($corner in 0..3) {
        $g.DrawLine($pen,-18,-9,-18,-14)
        $g.DrawArc($pen,-18,-18,8,8,180,90)
        $g.DrawLine($pen,-14,-18,-9,-18)
        $g.RotateTransform(90)
    }
    $g.FillEllipse([Drawing.Brushes]::White,-8,-8,16,16)
    $stream = [IO.MemoryStream]::new()
    $bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
    $images += ,$stream.ToArray()
    $g.Dispose()
    $bitmap.Dispose()
    $bg.Dispose()
    $stream.Dispose()
    $brush.Dispose()
    $pen.Dispose()
}
$writer = [IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot\QingLu.ico"))
try {
    $writer.Write([int16]0)
    $writer.Write([int16]1)
    $writer.Write([int16]$sizes.Count)
    $offset = 6+16*$sizes.Count
    for($i=0;$i -lt $sizes.Count;$i++) {
        $writer.Write([byte]($sizes[$i]%256))
        $writer.Write([byte]($sizes[$i]%256))
        $writer.Write([int16]0)
        $writer.Write([int16]1)
        $writer.Write([int16]32)
        $writer.Write([int]$images[$i].Length)
        $writer.Write([int]$offset)
        $offset += $images[$i].Length
    }
    foreach ($image in $images) { $writer.Write([byte[]]$image) }
} finally { $writer.Dispose() }
