param([string]$PriPath, [string]$ResourceDumpPath)

$ErrorActionPreference = 'Stop'
$strings = Join-Path (Split-Path $PSScriptRoot -Parent) 'NcerLauncher/Strings'
$resources = @{}
foreach ($locale in 'en-US', 'zh-CN') {
    [xml]$file = Get-Content -LiteralPath (Join-Path $strings "$locale/Resources.resw") -Encoding UTF8 -Raw
    $values = @{}
    foreach ($entry in $file.root.data) {
        if ($values.ContainsKey($entry.name) -or [string]::IsNullOrWhiteSpace($entry.value)) {
            throw "Duplicate or empty resource in ${locale}: $($entry.name)"
        }
        $values.Add($entry.name, $entry.value)
    }
    if ($values.Count -eq 0) { throw "No resources in $locale." }
    $resources.Add($locale, $values)
}
$english = $resources['en-US']
$chinese = $resources['zh-CN']
function Test-PriLanguages([string]$dumpPath) {
    [xml]$dump = Get-Content -LiteralPath $dumpPath -Raw
    $map = $dump.SelectSingleNode('//ResourceMap/ResourceMapSubtree[@name="Resources"]')
    if (-not $map) { throw 'Application strings are missing from the resource index.' }
    $index = @{}
    foreach ($entry in $map.NamedResource) { $index[$entry.name] = $entry }
    foreach ($key in $english.Keys) {
        foreach ($locale in 'en-US', 'zh-CN') {
            $candidate = $index[$key].Candidate | Where-Object { $_.qualifiers -eq "Language-$locale" }
            if (-not $candidate -or $candidate.Value -cne $resources[$locale][$key]) {
                throw "Incorrect or missing PRI value for $locale/$key."
            }
        }
    }
}
foreach ($key in @($english.Keys) + @($chinese.Keys) | Sort-Object -Unique) {
    if (-not ($english.ContainsKey($key) -and $chinese.ContainsKey($key))) {
        throw "Resource is missing a translation: $key"
    }
    $placeholders = '\{\d+(?=[,:}])'
    $enFields = ([regex]::Matches($english[$key], $placeholders).Value | Sort-Object) -join ','
    $zhFields = ([regex]::Matches($chinese[$key], $placeholders).Value | Sort-Object) -join ','
    if ($enFields -ne $zhFields) { throw "Resource placeholders differ: $key" }
}

if ($PriPath) {
    $sdk = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin'
    $makePri = Get-ChildItem -LiteralPath $sdk -Directory |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
        Sort-Object { [version]$_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName 'x64/makepri.exe' } |
        Where-Object { Test-Path -LiteralPath $_ } |
        Select-Object -First 1
    if (-not $makePri) { throw 'Install MakePri from the Windows SDK to validate the package resources.' }
    $ResourceDumpPath = Join-Path ([IO.Path]::GetTempPath()) "NcerLauncher-pri-$([guid]::NewGuid().ToString('N')).xml"
    try {
        & $makePri dump /if $PriPath /of $ResourceDumpPath | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'Could not read the resource index.' }
        Test-PriLanguages $ResourceDumpPath
    } finally {
        if (Test-Path -LiteralPath $ResourceDumpPath) { Remove-Item -LiteralPath $ResourceDumpPath }
    }
} elseif ($ResourceDumpPath) {
    Test-PriLanguages $ResourceDumpPath
}

Write-Host "Validated $($english.Count) localization keys."
