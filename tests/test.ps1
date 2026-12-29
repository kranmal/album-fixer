# Builds and runs the tests. Pass -Screenshot <file.png> to also draw the window with made-up music.
param([string]$Screenshot='')
$src=Join-Path (Split-Path $PSScriptRoot) 'source'; $exe=Join-Path $env:TEMP 'album-fixer-tests.exe'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:exe /main:Tests "/out:$exe" "/win32manifest:$src\app.manifest" "/win32icon:$src\app.ico" /r:Microsoft.CSharp.dll "$src\Core.cs" "$src\App.cs" "$PSScriptRoot\Tests.cs"
if($LASTEXITCODE){exit 1}
& $exe $Screenshot; $code=$LASTEXITCODE; Remove-Item $exe; exit $code