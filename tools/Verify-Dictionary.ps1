param([string]$DictionaryFile, [switch]$CheckUi, [switch]$Stress)
$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
$dotnet = (Get-Command dotnet).Source
$dotnetRoot = Split-Path $dotnet -Parent
$sdk = Get-ChildItem (Join-Path $dotnetRoot 'sdk') -Directory | Where-Object Name -Like '10.*' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$referencePack = Get-ChildItem (Join-Path $dotnetRoot 'packs/Microsoft.NETCore.App.Ref') -Directory | Where-Object Name -Like '10.*' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$probeDirectory = Join-Path ([IO.Path]::GetTempPath()) ('Windtranslator-Dictionary-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $probeDirectory | Out-Null
$probeAssembly = Join-Path $probeDirectory 'DictionaryProbe.dll'
$compilerArguments = @('/nologo', '/target:exe', '/nullable:enable', '/langversion:preview', ('/out:"' + $probeAssembly + '"'))
$compilerArguments += Get-ChildItem (Join-Path $referencePack.FullName 'ref/net10.0/*.dll') | ForEach-Object { '/r:"' + $_.FullName + '"' }
$compilerArguments += @('Models/DictionaryModels.cs', 'Models/TranslationModels.cs', 'Services/DictionaryService.cs', 'Services/StarDictReader.cs', 'tools/DictionaryProbe.cs.txt', 'tools/DictionaryControllerProbe.cs.txt') | ForEach-Object { '"' + (Join-Path $repository $_) + '"' }
# Exercise the actual page stores and async window methods without starting WinUI.
$pageSource = Get-Content (Join-Path $repository 'Pages/DictionaryPage.cs') -Raw
$settingsSource = Get-Content (Join-Path $repository 'Pages/SettingsPage.cs') -Raw
$windowSource = Get-Content (Join-Path $repository 'MainWindow.Dictionary.cs') -Raw
$controllerSource = "using System; using System.Collections.Generic; using System.Linq; using System.Threading; using System.Threading.Tasks; using Windtranslator.Models; using Windtranslator.Services; namespace Windtranslator;`n"
$controllerSource += $pageSource.Substring($pageSource.IndexOf('public sealed record DictionaryPageState'), $pageSource.IndexOf('public sealed class DictionaryPageView') - $pageSource.IndexOf('public sealed record DictionaryPageState'))
$controllerSource += $settingsSource.Substring($settingsSource.IndexOf('public sealed record OfflineModelRow'), $settingsSource.IndexOf('public sealed class SettingsPageView') - $settingsSource.IndexOf('public sealed record OfflineModelRow'))
$controllerSource += "public sealed partial class MainWindow {`n"
$controllerStart = $windowSource.IndexOf('    private async Task LoadDictionaryInfoAsync()')
$controllerSource += $windowSource.Substring($controllerStart, $windowSource.IndexOf('    private async void HandleDictionaryAction') - $controllerStart)
$controllerStart = $windowSource.IndexOf('    private void DictionaryQueryChanged')
$controllerSource += $windowSource.Substring($controllerStart, $windowSource.IndexOf('    private void CancelDictionaryOperations') - $controllerStart)
$controllerSource += "}`n"
$controllerFile = Join-Path $probeDirectory 'Controller.cs'
$controllerSource | Set-Content -LiteralPath $controllerFile -Encoding UTF8
$compilerArguments += '"' + $controllerFile + '"'
$responseFile = Join-Path $probeDirectory 'compile.rsp'
$compilerArguments | Set-Content -LiteralPath $responseFile -Encoding UTF8
& $dotnet (Join-Path $sdk.FullName 'Roslyn/bincore/csc.dll') ('@' + $responseFile)
if ($LASTEXITCODE -ne 0) { throw 'Dictionary probe compilation failed.' }
@{ runtimeOptions = @{ tfm = 'net10.0'; framework = @{ name = 'Microsoft.NETCore.App'; version = '10.0.0' } } } |
    ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $probeDirectory 'DictionaryProbe.runtimeconfig.json') -Encoding UTF8
$probeArguments = @()
if ($DictionaryFile) { $probeArguments += $DictionaryFile }
if ($Stress) { $probeArguments += '--stress' }
& $dotnet $probeAssembly @probeArguments
if ($LASTEXITCODE -ne 0) { throw 'Dictionary behavioral checks failed.' }
Write-Host "Probe artifacts: $probeDirectory"

if ($CheckUi) {
    # Check C# against already restored references and generated XAML sources. No MSBuild, packaging or app launch.
    $assets = Get-Content (Join-Path $repository 'obj/project.assets.json') -Raw | ConvertFrom-Json
    [xml]$project = Get-Content (Join-Path $repository 'Windtranslator.csproj') -Raw
    $framework = @($project.Project.PropertyGroup.TargetFramework | Where-Object { $_ })[0]
    $target = $assets.targets.$framework
    $packageRoot = $assets.packageFolders.PSObject.Properties.Name | Select-Object -First 1
    $uiArguments = @('/nologo', '/target:library', '/nullable:enable', '/langversion:preview', '/unsafe', '/nowarn:1701,1702', ('/out:"' + (Join-Path $probeDirectory 'Windtranslator.UiCheck.dll') + '"'))
    $uiArguments += Get-ChildItem (Join-Path $referencePack.FullName 'ref/net10.0/*.dll') | ForEach-Object { '/r:"' + $_.FullName + '"' }
    foreach ($package in $target.PSObject.Properties) {
        if (!$package.Value.compile) { continue }
        $relativePackage = $assets.libraries.($package.Name).path
        foreach ($file in $package.Value.compile.PSObject.Properties.Name) {
            if ($file -like '*.dll') { $uiArguments += '/r:"' + (Join-Path $packageRoot ($relativePackage + '/' + $file)) + '"' }
        }
    }
    $sdkDependency = $assets.project.frameworks.$framework.downloadDependencies | Where-Object name -EQ 'Microsoft.Windows.SDK.NET.Ref'
    $windowsSdkVersion = $sdkDependency.version.Trim('[', ']').Split(',')[0].Trim()
    $uiArguments += Get-ChildItem (Join-Path $packageRoot "microsoft.windows.sdk.net.ref/$windowsSdkVersion/lib/net8.0/*.dll") | ForEach-Object { '/r:"' + $_.FullName + '"' }
    $sources = @(Get-ChildItem $repository -Filter '*.cs' -File)
    foreach ($sourceDirectory in @('Models', 'Pages', 'Services')) {
        $sources += Get-ChildItem (Join-Path $repository $sourceDirectory) -Filter '*.cs' -File -Recurse
    }
    $uiArguments += $sources | ForEach-Object { '"' + $_.FullName + '"' }
    $generated = Join-Path $repository "obj/x64/Debug/$framework/win-x64"
    foreach ($file in @('App.g.i.cs', 'XamlTypeInfo.g.cs')) { $uiArguments += '"' + (Join-Path $generated $file) + '"' }
    $uiResponse = Join-Path $probeDirectory 'ui.rsp'
    $uiArguments | Set-Content -LiteralPath $uiResponse -Encoding UTF8
    & $dotnet (Join-Path $sdk.FullName 'Roslyn/bincore/csc.dll') ('@' + $uiResponse)
    if ($LASTEXITCODE -ne 0) { throw 'Application C# type check failed.' }
    Write-Host 'Application C# type check passed (existing generated XAML; no full build).'
}
