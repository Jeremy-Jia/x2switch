param([string]$OutputDirectory=(Join-Path (Split-Path $PSScriptRoot -Parent) 'assets'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
function Draw-Icon([int]$size){
 $bitmap=New-Object Drawing.Bitmap($size,$size,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
 $g=[Drawing.Graphics]::FromImage($bitmap)
 $g.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
 $g.PixelOffsetMode=[Drawing.Drawing2D.PixelOffsetMode]::HighQuality
 $g.Clear([Drawing.Color]::Transparent)
 $g.ScaleTransform(($size/256.0),($size/256.0))
 $path=New-Object Drawing.Drawing2D.GraphicsPath
 $path.AddArc(8,8,96,96,180,90);$path.AddArc(152,8,96,96,270,90);$path.AddArc(152,152,96,96,0,90);$path.AddArc(8,152,96,96,90,90);$path.CloseFigure()
 $background=New-Object Drawing.SolidBrush([Drawing.ColorTranslator]::FromHtml('#171C16'))
 $outline=New-Object Drawing.Pen([Drawing.ColorTranslator]::FromHtml('#46513F'),3)
 $green=New-Object Drawing.Pen([Drawing.ColorTranslator]::FromHtml('#9BF00B'),21)
 $white=New-Object Drawing.Pen([Drawing.ColorTranslator]::FromHtml('#F2F5EF'),21)
 $route=New-Object Drawing.Pen([Drawing.ColorTranslator]::FromHtml('#9BF00B'),8)
 try {
  $g.FillPath($background,$path);$g.DrawPath($outline,$path)
  foreach($pen in @($green,$white,$route)){$pen.StartCap=[Drawing.Drawing2D.LineCap]::Round;$pen.EndCap=[Drawing.Drawing2D.LineCap]::Round;$pen.LineJoin=[Drawing.Drawing2D.LineJoin]::Round}
  $g.DrawLine($green,59,83,106,162);$g.DrawLine($green,106,83,59,162)
  $digit=New-Object Drawing.Drawing2D.GraphicsPath
  try{$digit.AddBezier(146,95,146,62,204,60,204,95);$digit.AddBezier(204,95,204,118,147,135,147,162);$digit.AddLine(147,162,205,162);$g.DrawPath($white,$digit)}finally{$digit.Dispose()}
  $g.DrawLine($route,58,202,199,202);$g.DrawLine($route,186,189,199,202);$g.DrawLine($route,199,202,186,215)
 }finally{foreach($resource in @($path,$background,$outline,$green,$white,$route,$g)){$resource.Dispose()}}
 return ,$bitmap
}
$sizes=@(256,128,64,48,32,24,16)
$images=@()
foreach($size in $sizes){
 $bitmap=Draw-Icon $size;$stream=New-Object IO.MemoryStream
 try{$bitmap.Save($stream,[Drawing.Imaging.ImageFormat]::Png);$images+=@([pscustomobject]@{Size=$size;Bytes=$stream.ToArray()});if($size -eq 256){$bitmap.Save((Join-Path $OutputDirectory 'app.png'),[Drawing.Imaging.ImageFormat]::Png)}}finally{$stream.Dispose();$bitmap.Dispose()}
}
$file=[IO.File]::Create((Join-Path $OutputDirectory 'app.ico'));$writer=New-Object IO.BinaryWriter($file)
try{
 $writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]$images.Count)
 $offset=6+16*$images.Count
 foreach($image in $images){$dimension=if($image.Size -eq 256){0}else{$image.Size};$writer.Write([byte]$dimension);$writer.Write([byte]$dimension);$writer.Write([byte]0);$writer.Write([byte]0);$writer.Write([uint16]1);$writer.Write([uint16]32);$writer.Write([uint32]$image.Bytes.Length);$writer.Write([uint32]$offset);$offset+=$image.Bytes.Length}
 foreach($image in $images){$writer.Write([byte[]]$image.Bytes)}
}finally{$writer.Dispose()}
Write-Output ('Generated multi-resolution icon: '+(Join-Path $OutputDirectory 'app.ico'))
