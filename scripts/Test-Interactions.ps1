param([string]$OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/interaction-review/automated'), [switch]$Windowed)
$ErrorActionPreference = 'Stop'
$profileDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if ($profileDirectory.TrimEnd('\') -eq (Join-Path $env:LOCALAPPDATA 'NcerLauncher').TrimEnd('\')) { throw 'Use an isolated test directory.' }
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$executable = [IO.Path]::GetFullPath((Join-Path $projectRoot 'NcerLauncher/bin/x64/Debug/net10.0-windows10.0.26100.0/win-x64/NcerLauncher.exe'))
$profileArgument = '--interaction-data=' + [regex]::Escape($profileDirectory) + '(?=["\s]|$)'
Get-CimInstance Win32_Process -Filter "Name='NcerLauncher.exe'" |
    Where-Object { $_.ExecutablePath -eq $executable -and $_.CommandLine -match $profileArgument } |
    ForEach-Object { Stop-Process -Id $_.ProcessId }
New-Item -ItemType Directory -Path $profileDirectory -Force | Out-Null
# Entirely synthetic, isolated data; no user settings or installed-app catalog is read.
$testApps = @(0..79 | ForEach-Object {
    @{ Id = "test:$_"; Name = "测试应用 $_"; Target = "C:\NcerLauncher-Test-Only\app$_.exe"; Kind = 'Exe'; Sources = @(); IconLocation = 'C:\Windows\System32\shell32.dll,2' }
})
$placements = @{}
0..79 | ForEach-Object { $placements["test:$_"] = $(if ($_ -lt 14) { 'folder:motion' } else { $null }) }
$state = @{
    WindowedMode = [bool]$Windowed
    Version = 3; SourceLayoutInitialized = $true; SmartSortDefault = $true; ExpireUnusedPins = $false
    ManualApps = $testApps; Order = @('folder:motion') + @($testApps[14..79] | ForEach-Object { $_.Id })
    Folders = @(@{ Id = 'folder:motion'; Name = '动画测试'; Children = @($testApps[0..13] | ForEach-Object { $_.Id }) })
    PlacementOverrides = $placements
}
$state | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $profileDirectory 'settings.json') -Encoding utf8
dotnet build (Join-Path $projectRoot 'NcerLauncher/NcerLauncher.csproj') -p:Platform=x64
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$started = [DateTime]::UtcNow
Start-Process -FilePath $executable -ArgumentList @('--keep-open', "`"--interaction-data=$profileDirectory`"", '--validate-interactions', "`"--benchmark-output=$profileDirectory/visual-review.json`"") -WindowStyle Hidden
$resultsPath = Join-Path $profileDirectory 'interaction-results.json'
for ($attempt = 0; $attempt -lt 100; $attempt++) {
    Start-Sleep -Milliseconds 500
    if ((Test-Path -LiteralPath $resultsPath) -and (Get-Item -LiteralPath $resultsPath).LastWriteTimeUtc -ge $started) {
        $report = Get-Content -LiteralPath $resultsPath -Raw | ConvertFrom-Json
        $failed = @($report.Checks.PSObject.Properties | Where-Object { -not $_.Value })
        if ($failed.Count) { throw "Failed interaction checks: $($failed.Name -join ', '). See $resultsPath" }
        Write-Output "$(@($report.Checks.PSObject.Properties).Count) interaction checks passed. Results: $resultsPath"
        exit 0
    }
}
throw "Interaction validation timed out. See $profileDirectory"
