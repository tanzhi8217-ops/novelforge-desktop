param([string]$OutputDir = (Join-Path $PSScriptRoot 'build'))
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
if (-not (Test-Path -LiteralPath (Join-Path $fx 'csc.exe'))) { $fx = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319' }
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$OutputDir = (Resolve-Path $OutputDir).Path

$libs = @('System.dll','System.Core.dll','System.Xaml.dll','System.Web.Extensions.dll','System.Security.dll','System.Net.Http.dll','WPF/WindowsBase.dll','WPF/PresentationCore.dll','WPF/PresentationFramework.dll')
$refs = @($libs | ForEach-Object {'/reference:' + (Join-Path $fx $_)})
$files = @('Book.cs','Ledger.cs','Quality.cs','Memory.cs','Engine.cs','Pipeline.cs','Dialogs.cs','LedgerDialog.cs','Studio.cs','Training.cs','TrainingDialog.cs','Planning.cs','ProjectBoard.cs','Theme.cs','Version.cs','Tests.cs') | ForEach-Object {Join-Path $PSScriptRoot $_}
$testExe = Join-Path $OutputDir 'NovelForge.Tests.exe'

& (Join-Path $fx 'csc.exe') /nologo /utf8output /codepage:65001 /target:exe /main:NovelForge.Tests.TestRunner /platform:anycpu "/out:$testExe" @refs @files
if ($LASTEXITCODE -ne 0) { throw '测试程序编译失败' }

& $testExe
if ($LASTEXITCODE -ne 0) { throw "自动化测试未通过（退出码 $LASTEXITCODE）" }
Write-Output '全部自动化测试通过。'
