$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
$dotnetRoot = Split-Path (Get-Command dotnet).Source -Parent
$sdk = Get-ChildItem (Join-Path $dotnetRoot 'sdk') -Directory | Where-Object Name -Like '10.*' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$pack = Get-ChildItem (Join-Path $dotnetRoot 'packs/Microsoft.NETCore.App.Ref') -Directory | Where-Object Name -Like '10.*' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$probeDirectory = Join-Path ([IO.Path]::GetTempPath()) ('Windtranslator-FileImport-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $probeDirectory | Out-Null
$page = Get-Content (Join-Path $repository 'Pages/FileTranslationPage.cs') -Raw
$window = Get-Content (Join-Path $repository 'MainWindow.FileTranslation.cs') -Raw
$code = "using Microsoft.UI.Xaml; using Microsoft.UI.Xaml.Controls; using System; using System.Collections.Generic; using System.IO; using System.Threading; using System.Threading.Tasks; using Windows.Storage; using Windows.ApplicationModel.DataTransfer; using Windtranslator.Services; namespace Windtranslator {`n"
$start = $page.IndexOf('public sealed record FileTranslationModeOption')
$code += $page.Substring($start, $page.IndexOf('public sealed class FileTranslationPageView') - $start)
$code += "public sealed partial class MainWindow {`n"
$start = $window.IndexOf('    private void FileTranslation_DragOver')
$code += $window.Substring($start, $window.IndexOf('    private async Task PickTextFileAsync') - $start)
$start = $window.IndexOf('    private async Task<bool> ImportTextFileAsync')
$code += $window.Substring($start, $window.IndexOf('    private async Task TranslateFileAsync') - $start)
$start = $window.IndexOf('    private void ConfirmClearTextFile')
$code += $window.Substring($start, $window.IndexOf('    private void CopyFileOutput') - $start)
$shell = Get-Content (Join-Path $repository 'MainWindow.xaml.cs') -Raw
$start = $shell.IndexOf('    private static List<string> SplitTextIntoChunks')
$code += $shell.Substring($start, $shell.IndexOf('    private static string FormatFileSize') - $start)
$code += "} }`n"
$controller = Join-Path $probeDirectory 'Controller.cs'
$code | Set-Content -LiteralPath $controller -Encoding UTF8
$arguments = @('/nologo', '/target:exe', '/nullable:enable', '/langversion:preview', ('/out:"' + $probeDirectory + '/Probe.dll"'))
$arguments += Get-ChildItem (Join-Path $pack.FullName 'ref/net10.0/*.dll') | ForEach-Object { '/r:"' + $_.FullName + '"' }
$arguments += @('Models/TranslationModels.cs', 'Services/FileTextImportService.cs', 'Services/TranslationService.cs', 'Services/DeepSeekDocumentTranslation.cs', 'tools/FileImportProbe.cs.txt') | ForEach-Object { '"' + (Join-Path $repository $_) + '"' }
$arguments += '"' + $controller + '"'
$response = Join-Path $probeDirectory 'compile.rsp'
$arguments | Set-Content -LiteralPath $response -Encoding UTF8
& dotnet (Join-Path $sdk.FullName 'Roslyn/bincore/csc.dll') ('@' + $response)
if ($LASTEXITCODE -ne 0) { throw 'File import probe compilation failed.' }
@{ runtimeOptions = @{ tfm = 'net10.0'; framework = @{ name = 'Microsoft.NETCore.App'; version = '10.0.0' } } } | ConvertTo-Json -Depth 4 |
    Set-Content -LiteralPath (Join-Path $probeDirectory 'Probe.runtimeconfig.json') -Encoding UTF8
& dotnet (Join-Path $probeDirectory 'Probe.dll')
if ($LASTEXITCODE -ne 0) { throw 'File import checks failed.' }
Write-Host "Probe artifacts: $probeDirectory"
