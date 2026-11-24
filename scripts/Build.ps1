param([switch]$Installer, [string]$OutputDirectory, [string]$InnoCompilerPath)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$project = Join-Path $projectRoot 'NcerLauncher/NcerLauncher.csproj'
$output = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory) } else { Join-Path $projectRoot 'artifacts' }
$publish = Join-Path $output 'publish'
dotnet run --project (Join-Path $projectRoot 'tests/NcerLauncher.Tests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Core verification failed.' }
dotnet publish $project -c Release -p:Platform=x64 -p:Distribution=Exe -r win-x64 --self-contained true -o $publish
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
if (-not (Test-Path (Join-Path $publish 'NcerLauncher.pri')) -or -not (Test-Path (Join-Path $publish 'MainWindow.xbf'))) { throw 'Published WinUI resources are missing.' }
if (-not (Test-Path (Join-Path $publish 'Controls/AppIcon.xbf'))) { throw 'Published icon component is missing.' }
& (Join-Path $PSScriptRoot 'Test-LocalizationResources.ps1') -PriPath (Join-Path $publish 'NcerLauncher.pri')
if ($Installer) {
    $compilerPaths = if ($InnoCompilerPath) { @($InnoCompilerPath) } else {
        @("${env:ProgramFiles(x86)}/Inno Setup 6/ISCC.exe", "$env:ProgramFiles/Inno Setup 6/ISCC.exe", "$env:LOCALAPPDATA/Programs/Inno Setup 6/ISCC.exe")
    }
    $compiler = $compilerPaths | Where-Object {
        (Test-Path -LiteralPath $_ -PathType Leaf) -and
        (Test-Path -LiteralPath (Join-Path (Split-Path $_ -Parent) 'Languages/ChineseSimplified.isl') -PathType Leaf)
    } | Select-Object -First 1
    if (-not $compiler) { throw 'Install Inno Setup 6.5 or later with Languages/ChineseSimplified.isl to build the bilingual installer.' }
    $version = (dotnet msbuild $project -nologo -getProperty:Version | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $version -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected a three-part project Version.' }
    $installerOutput = Join-Path $output 'installer'
    & $compiler "/DMyAppVersion=$version" "/DPublishDir=$publish" "/O$installerOutput" (Join-Path $projectRoot 'installer/NcerLauncher.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
}
