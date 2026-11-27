param([string]$OutputDir = (Join-Path $PSScriptRoot 'build'))
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $fx 'csc.exe'))) { $fx = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319' }
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$OutputDir = (Resolve-Path $OutputDir).Path
Add-Type -AssemblyName System.Drawing
$png = [Drawing.Bitmap]::new(64,64)
$g = [Drawing.Graphics]::FromImage($png)
$g.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.Clear([Drawing.ColorTranslator]::FromHtml('#204735'))
$pen = [Drawing.Pen]::new([Drawing.ColorTranslator]::FromHtml('#F7E7B9'),3)
$g.DrawBezier($pen,9,16,16,14,25,16,32,22)
$g.DrawBezier($pen,32,22,40,16,49,14,55,16)
$g.DrawLine($pen,9,16,9,43)
$g.DrawLine($pen,55,16,55,43)
$g.DrawBezier($pen,9,43,19,42,27,44,32,50)
$g.DrawBezier($pen,32,50,40,44,48,42,55,43)
$g.DrawLine($pen,32,22,32,50)
$stream = [IO.MemoryStream]::new()
$png.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
$iconPath = Join-Path $OutputDir 'app.ico'
$ico = [IO.BinaryWriter]::new([IO.File]::Create($iconPath))
try {
    $ico.Write([uint16]0); $ico.Write([uint16]1); $ico.Write([uint16]1)
    foreach ($value in @(64,64,0,0)) {$ico.Write([byte]$value)}
    $ico.Write([uint16]1); $ico.Write([uint16]32); $ico.Write([uint32]$stream.Length); $ico.Write([uint32]22)
    $ico.Write($stream.ToArray())
} finally { $ico.Dispose(); $stream.Dispose(); $pen.Dispose(); $g.Dispose(); $png.Dispose() }
$libs = @('System.dll','System.Core.dll','System.Xaml.dll','System.Web.Extensions.dll','System.Security.dll','System.Net.Http.dll','WPF/WindowsBase.dll','WPF/PresentationCore.dll','WPF/PresentationFramework.dll')
$refs = @($libs | ForEach-Object {'/reference:' + (Join-Path $fx $_)})
$files = @('Book.cs','Ledger.cs','Quality.cs','Memory.cs','Engine.cs','Pipeline.cs','Dialogs.cs','LedgerDialog.cs','Studio.cs','Training.cs','TrainingDialog.cs','Planning.cs','ProjectBoard.cs','Theme.cs','Version.cs') | ForEach-Object {Join-Path $PSScriptRoot $_}
$exe = Join-Path $OutputDir '网文工坊.exe'
& (Join-Path $fx 'csc.exe') /nologo /utf8output /codepage:65001 /target:winexe /platform:anycpu /optimize+ "/out:$exe" "/win32icon:$iconPath" "/resource:$(Join-Path $PSScriptRoot 'Window.xaml'),Window.xaml" "/resource:$(Join-Path $PSScriptRoot 'DarkTheme.xaml'),DarkTheme.xaml" "/resource:$(Join-Path $PSScriptRoot 'trainer.py'),trainer.py" @refs @files
if ($LASTEXITCODE -ne 0) {throw 'C# 编译失败'}
Write-Output $exe
