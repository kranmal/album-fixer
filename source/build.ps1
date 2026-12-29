# Rebuilds "Album Fixer.exe" with the compiler that comes with Windows. Quit the app first.
$here=$PSScriptRoot; $out=Split-Path $here
Add-Type -AssemblyName System.Drawing
$ico=Join-Path $here 'app.ico'
if(-not (Test-Path $ico)){
  $b=New-Object Drawing.Bitmap 256,256; $g=[Drawing.Graphics]::FromImage($b); $g.SmoothingMode='AntiAlias'
  $g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(20,92,158))),8,8,240,240)
  $p=New-Object Drawing.Pen ([Drawing.Color]::FromArgb(120,255,255,255)),6; $g.DrawEllipse($p,44,44,168,168)
  $g.FillEllipse([Drawing.Brushes]::White,84,84,88,88); $g.FillEllipse((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(20,92,158))),114,114,28,28); $g.Dispose()
  $m=New-Object IO.MemoryStream; $b.Save($m,[Drawing.Imaging.ImageFormat]::Png); $png=$m.ToArray()
  $w=New-Object IO.BinaryWriter ([IO.File]::Create($ico)); $w.Write([uint16]0);$w.Write([uint16]1);$w.Write([uint16]1);$w.Write([byte[]](0,0,0,0));$w.Write([uint16]1);$w.Write([uint16]32);$w.Write([uint32]$png.Length);$w.Write([uint32]22);$w.Write($png);$w.Close()
}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ "/out:$out\Album Fixer.exe" "/win32icon:$ico" "/win32manifest:$here\app.manifest" /r:Microsoft.CSharp.dll "$here\Core.cs" "$here\App.cs"
exit $LASTEXITCODE
