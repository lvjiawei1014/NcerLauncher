param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/interaction-review/automated'),
    [switch]$Windowed,
    [ValidateSet('system', 'en-US', 'zh-CN')][string]$UiLanguage = 'system',
    [string]$Executable,
    [string]$PackageFamilyName
)
$ErrorActionPreference = 'Stop'
$profileDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if ($profileDirectory.TrimEnd('\') -eq (Join-Path $env:LOCALAPPDATA 'NcerLauncher').TrimEnd('\')) { throw 'Use an isolated test directory.' }
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if ($Executable -and $PackageFamilyName) { throw 'Specify an executable or a package family, not both.' }
$build = -not ($Executable -or $PackageFamilyName)
if ($PackageFamilyName) {
    $package = Get-AppxPackage | Where-Object PackageFamilyName -EQ $PackageFamilyName | Select-Object -First 1
    if (-not $package) { throw "Package is not registered: $PackageFamilyName" }
    $Executable = Join-Path $package.InstallLocation 'NcerLauncher.exe'
} elseif ($build) {
    $Executable = Join-Path $projectRoot 'NcerLauncher/bin/x64/Debug/net10.0-windows10.0.26100.0/win-x64/NcerLauncher.exe'
}
$Executable = [IO.Path]::GetFullPath($Executable)
$profileArgument = '--interaction-data=' + [regex]::Escape($profileDirectory) + '(?=["\s]|$)'
Get-CimInstance Win32_Process -Filter "Name='NcerLauncher.exe'" |
    Where-Object { $_.ExecutablePath -eq $executable -and $_.CommandLine -match $profileArgument } |
    ForEach-Object { Stop-Process -Id $_.ProcessId }
New-Item -ItemType Directory -Path $profileDirectory -Force | Out-Null
# Entirely synthetic, isolated data; no user settings or installed-app catalog is read.
$testApps = @(0..79 | ForEach-Object {
    @{ Id = "test:$_"; Name = $(if ($UiLanguage -eq 'en-US') { "Sample app $_" } else { "测试应用 $_" }); Target = "C:\NcerLauncher-Test-Only\app$_.exe"; Kind = 'Exe'; Sources = @(); IconLocation = 'C:\Windows\System32\shell32.dll,2' }
})
$placements = @{}
0..79 | ForEach-Object { $placements["test:$_"] = $(if ($_ -lt 14) { 'folder:motion' } else { $null }) }
$state = @{
    WindowedMode = [bool]$Windowed
    UiLanguage = $UiLanguage
    Version = 3; SourceLayoutInitialized = $true; SmartSortDefault = $true; ExpireUnusedPins = $false
    ManualApps = $testApps; Order = @('folder:motion') + @($testApps[14..79] | ForEach-Object { $_.Id })
    Folders = @(@{ Id = 'folder:motion'; Name = $(if ($UiLanguage -eq 'en-US') { 'Sample folder' } else { '测试文件夹' }); Children = @($testApps[0..13] | ForEach-Object { $_.Id }) })
    PlacementOverrides = $placements
}
$state | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $profileDirectory 'settings.json') -Encoding utf8
if ($build) {
    dotnet build (Join-Path $projectRoot 'NcerLauncher/NcerLauncher.csproj') -p:Platform=x64
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}
$started = [DateTime]::UtcNow
$arguments = @('--keep-open', "`"--interaction-data=$profileDirectory`"", '--validate-interactions', "`"--benchmark-output=$profileDirectory/visual-review.json`"")
if ($PackageFamilyName) {
    if (-not ('NcerLauncher.Testing.PackageActivation' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace NcerLauncher.Testing {
    public static class PackageActivation {
        [ComImport, Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IApplicationActivationManager {
            void ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appId, [MarshalAs(UnmanagedType.LPWStr)] string args, uint options, out uint pid);
        }
        public static uint Activate(string appId, string args) {
            var type = Type.GetTypeFromCLSID(new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C"));
            var manager = (IApplicationActivationManager)Activator.CreateInstance(type);
            manager.ActivateApplication(appId, args, 0, out uint pid);
            return pid;
        }
    }
}
'@
    }
    $testPid = [NcerLauncher.Testing.PackageActivation]::Activate("$PackageFamilyName!App", ($arguments -join ' '))
} else {
    $testPid = (Start-Process -FilePath $Executable -ArgumentList $arguments -WindowStyle Hidden -PassThru).Id
}
$resultsPath = Join-Path $profileDirectory 'interaction-results.json'
try {
    for ($attempt = 0; $attempt -lt 100; $attempt++) {
        Start-Sleep -Milliseconds 500
        if ((Test-Path -LiteralPath $resultsPath) -and (Get-Item -LiteralPath $resultsPath).LastWriteTimeUtc -ge $started) {
            $report = Get-Content -LiteralPath $resultsPath -Raw | ConvertFrom-Json
            $failed = @($report.Checks.PSObject.Properties | Where-Object { -not $_.Value })
            if ($failed.Count) { throw "Failed interaction checks: $($failed.Name -join ', '). See $resultsPath" }
            Write-Output "$(@($report.Checks.PSObject.Properties).Count) interaction checks passed. Results: $resultsPath"
            return
        }
    }
    throw "Interaction validation timed out. See $profileDirectory"
} finally {
    $testProcess = Get-CimInstance Win32_Process -Filter "ProcessId=$testPid" -ErrorAction SilentlyContinue
    if ($testProcess.ExecutablePath -eq $Executable -and $testProcess.CommandLine -match $profileArgument) {
        Stop-Process -Id $testPid -ErrorAction SilentlyContinue
    }
}
