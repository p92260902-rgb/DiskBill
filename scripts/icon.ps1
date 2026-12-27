# Optional maintainer task. Draw the same 32-unit receipt as src/Ui.cs.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$sizes = @(16,24,32,48,64,128,256)
$images = [System.Collections.Generic.List[byte[]]]::new()
foreach ($size in $sizes) {
    $bmp=[Drawing.Bitmap]::new($size,$size)
    $g=[Drawing.Graphics]::FromImage($bmp)
    $orange=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(235,86,39))
    $rect=[Drawing.Drawing2D.GraphicsPath]::new()
    $stream=[IO.MemoryStream]::new()
    try {
        $g.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.ScaleTransform($size/32,$size/32)
        $rect.AddArc(0,0,16,16,180,90)
        $rect.AddArc(16,0,16,16,270,90)
        $rect.AddArc(16,16,16,16,0,90)
        $rect.AddArc(0,16,16,16,90,90)
        $rect.CloseFigure()
        $g.FillPath($orange,$rect)
        $points=[Drawing.Point[]]@([Drawing.Point]::new(8,6),[Drawing.Point]::new(24,6),
            [Drawing.Point]::new(24,26),[Drawing.Point]::new(20,23),[Drawing.Point]::new(16,26),
            [Drawing.Point]::new(12,23),[Drawing.Point]::new(8,26))
        $g.FillPolygon([Drawing.Brushes]::White,$points)
        $g.FillRectangle($orange,11,10,10,2)
        $g.FillRectangle($orange,11,15,7,2)
        $bmp.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
        $images.Add($stream.ToArray())
    } finally {
        $g.Dispose()
        $bmp.Dispose()
        $orange.Dispose()
        $rect.Dispose()
        $stream.Dispose()
    }
}
$file=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot '..\src\DiskBill.ico')))
try {
    $file.Write([uint16]0)
    $file.Write([uint16]1)
    $file.Write([uint16]$sizes.Count)
    $offset=6+16*$sizes.Count
    for ($i=0;$i -lt $sizes.Count;$i++) {
        $file.Write([byte]($sizes[$i]%256))
        $file.Write([byte]($sizes[$i]%256))
        $file.Write([uint16]0)
        $file.Write([uint16]1)
        $file.Write([uint16]32)
        $file.Write([int]$images[$i].Length)
        $file.Write([int]$offset)
        $offset+=$images[$i].Length
    }
    foreach($image in $images){$file.Write($image)}
} finally {$file.Dispose()}
