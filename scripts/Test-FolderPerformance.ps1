param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$Executable,
    [ValidateSet(9,36,100)][int[]]$Sizes = @(9,36,100)
)
$ErrorActionPreference = 'Stop'
if (!$Executable) { $Executable = Join-Path $PSScriptRoot '../NcerLauncher/bin/x64/Release/net10.0-windows10.0.26100.0/win-x64/NcerLauncher.exe' }
foreach ($size in $Sizes) {
    $profileDir = [IO.Path]::GetFullPath((Join-Path $OutputDirectory "size-$size"))
    if (Test-Path $profileDir) { throw "Choose a fresh benchmark directory: $profileDir" }
    New-Item -Type Directory -Path $profileDir -Force | Out-Null
    $apps = @()
    $folders = @()
    $placements = @{}
    foreach ($group in 1,2) {
        $folderId = "folder:bench$group"
        $children = @(foreach ($i in 1..$size) {
            $id = "bench:$group-$i"
            $placements[$id] = $folderId
            $apps += @{ Id=$id; Name="App $group-$i"; Target="C:\NcerLauncher-Test-Only\$group-$i.exe"; Kind='Exe'; Sources=@(); IconLocation='C:\Windows\System32\shell32.dll,2' }
            $id
        })
        $folders += @{ Id=$folderId; Name="Folder $group"; Children=$children }
    }
    @{ Version=3; SourceLayoutInitialized=$true; ManualApps=$apps; Folders=$folders; Order=@($folders | ForEach-Object { $_.Id }); PlacementOverrides=$placements } |
        ConvertTo-Json -Depth 8 | Set-Content (Join-Path $profileDir 'settings.json') -Encoding utf8
    $process = Start-Process -FilePath $Executable -ArgumentList @('--keep-open','--benchmark-folders',('"--interaction-data=' + $profileDir + '"')) -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(180000)) { $process.Kill(); throw "Timed out: $profileDir" }
    $failure = Join-Path $profileDir 'folder-error.txt'
    if (Test-Path $failure) { throw (Get-Content $failure -Raw) }
    $samples = Get-Content (Join-Path $profileDir 'folder-samples.json') -Raw | ConvertFrom-Json
    if ($samples.Count -ne 61 -or @($samples | Where-Object { $_.Count -ne $size }).Count) {
        throw "Unexpected benchmark fixture or incomplete samples: $profileDir"
    }
    if (@($samples | Where-Object { $_.Layouts -gt 1 -or $_.Bounds -gt 9 }).Count) {
        throw "Folder layout or icon measurement budget exceeded: $profileDir"
    }
    $samples | Group-Object Scenario | ForEach-Object {
        $times = @($_.Group.ActivationToRenderMs | Sort-Object)
        $middle = ($times[[int][math]::Floor(($times.Count-1)/2)] + $times[[int][math]::Floor($times.Count/2)]) / 2
        [pscustomobject]@{
            Size = $size
            Scenario = $_.Name
            Samples = $times.Count
            MedianMs = $middle
            P95Ms = $times[[math]::Ceiling($times.Count*.95)-1]
            MaxMs = $times[-1]
        }
    }
}
