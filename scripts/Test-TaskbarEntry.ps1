param([string]$Executable = '', [switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (!$SkipBuild) {
    dotnet build "$root/NcerLauncher/NcerLauncher.csproj" -c Debug -p:Platform=x64
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}
if (!$Executable) { $Executable = "$root/NcerLauncher/bin/x64/Debug/net10.0-windows10.0.26100.0/win-x64/NcerLauncher.exe" }
$directory = Join-Path $root ("artifacts/taskbar-validation/" + [DateTime]::Now.ToString('yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force $directory | Out-Null
$process = Start-Process -FilePath $Executable -ArgumentList @('--background', '--validate-taskbar', "--interaction-data=`"$directory`"") -WindowStyle Hidden -PassThru
Write-Output "Validation PID=$($process.Id) Results=$directory"
if (!$process.WaitForExit(60000)) { throw "Validation is still running; inspect $directory and PID $($process.Id)." }
$report = Join-Path $directory 'taskbar-validation.json'
if (!(Test-Path $report)) { throw "Validation did not produce a report. Inspect $directory." }
$result = Get-Content $report -Raw | ConvertFrom-Json
$result | ConvertTo-Json -Depth 4
$failed = @($result.checks.PSObject.Properties | Where-Object { $_.Value -ne $true })
if ($failed.Count -gt 0 -or @($result.checks.PSObject.Properties).Count -lt 11) { throw "Taskbar validation failed: $($failed.Name -join ', ')" }
