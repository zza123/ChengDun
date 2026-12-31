# Render the same vector shield as the WPF navigation mark into a multi-size ICO.
Add-Type -AssemblyName System.Drawing
function Get-ShieldImageBytes([int]$scale) {
    $canvas = [Drawing.Bitmap]::new($scale,$scale)
    $gfx = [Drawing.Graphics]::FromImage($canvas)
    $gfx.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $gfx.ScaleTransform($scale/40.0,$scale/40.0)
    $edge=[Drawing.Drawing2D.GraphicsPath]::new()
    $edge.AddLine(20,1,36,7)
    $edge.AddLine(36,7,36,17)
    $edge.AddBezier(36,17,36,28,29,35,20,39)
    $edge.AddBezier(20,39,11,35,4,28,4,17)
    $edge.AddLine(4,17,4,7)
    $edge.CloseFigure()
    $brush=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(20,109,98))
    $pen=[Drawing.Pen]::new([Drawing.Color]::FromArgb(123,255,205),3.8)
    $pen.StartCap=$pen.EndCap=[Drawing.Drawing2D.LineCap]::Round
    $gfx.FillPath($brush,$edge)
    $gfx.DrawLine($pen,12,19,18,25)
    $gfx.DrawLine($pen,18,25,28,13)
    $stream=[IO.MemoryStream]::new()
    $canvas.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
    $canvas.Dispose()
    $gfx.Dispose()
    $edge.Dispose()
    $brush.Dispose()
    $pen.Dispose()
    $value=$stream.ToArray()
    $stream.Dispose()
    return ,$value
}
$sizes=@(16,32,48,64,128,256)
$icons=@{}
$writer=[IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot\build\shield.ico"))
try{
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $offset=6+16*$sizes.Count
    foreach($n in $sizes){
        $icons[$n]=Get-ShieldImageBytes $n
        $writer.Write([byte]($n%256))
        $writer.Write([byte]($n%256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([int]$icons[$n].Length)
        $writer.Write([int]$offset)
        $offset+=$icons[$n].Length
    }
    foreach($n in $sizes){$writer.Write([byte[]]$icons[$n])}
} finally { $writer.Dispose() }
