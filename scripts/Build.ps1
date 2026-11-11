param([switch]$Installer)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
dotnet run --project (Join-Path $projectRoot 'tests/NcerLauncher.Tests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Core verification failed.' }
dotnet publish (Join-Path $projectRoot 'NcerLauncher/NcerLauncher.csproj') -c Release -p:Platform=x64 -r win-x64 --self-contained true -o (Join-Path $projectRoot 'artifacts/publish')
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
if (-not (Test-Path (Join-Path $projectRoot 'artifacts/publish/NcerLauncher.pri')) -or -not (Test-Path (Join-Path $projectRoot 'artifacts/publish/MainWindow.xbf'))) { throw 'Published WinUI resources are missing.' }
if (-not (Test-Path (Join-Path $projectRoot 'artifacts/publish/Controls/AppIcon.xbf'))) { throw 'Published icon component is missing.' }
if ($Installer) {
    $compilerPaths = @("${env:ProgramFiles(x86)}/Inno Setup 6/ISCC.exe", "$env:ProgramFiles/Inno Setup 6/ISCC.exe", "$env:LOCALAPPDATA/Programs/Inno Setup 6/ISCC.exe")
    $compiler = $compilerPaths | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $compiler) { throw 'Install Inno Setup 6 to build the installer.' }
    & $compiler (Join-Path $projectRoot 'installer/NcerLauncher.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
}
