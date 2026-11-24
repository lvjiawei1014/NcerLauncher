param(
    [Parameter(Mandatory)][ValidateSet('Local', 'Store')][string]$Mode,
    [string]$PackageName,
    [string]$Publisher,
    [string]$PublisherDisplayName,
    [ValidatePattern('^[0-9A-Fa-f]{40}$')][string]$CertificateThumbprint,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'NcerLauncher/NcerLauncher.csproj'
$destination = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory) } else { Join-Path $root 'artifacts/msix' }
$output = Join-Path $destination $Mode

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$msbuild = if (Test-Path -LiteralPath $vswhere) {
    & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild/Current/Bin/amd64/MSBuild.exe' | Select-Object -First 1
}
if (-not $msbuild) { throw 'Install Visual Studio MSBuild and the Windows SDK MSIX packaging tools.' }
$sdkBin = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin'
$makePri = Get-ChildItem -LiteralPath $sdkBin -Directory |
    Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
    Sort-Object { [version]$_.Name } -Descending |
    ForEach-Object { Join-Path $_.FullName 'x64/makepri.exe' } |
    Where-Object { Test-Path -LiteralPath $_ } |
    Select-Object -First 1
if (-not $makePri) { throw 'Install MakePri from the Windows SDK to validate the package resources.' }

[xml]$manifest = Get-Content -LiteralPath (Join-Path $root 'NcerLauncher/Package.appxmanifest') -Raw
$identity = $manifest.Package.Identity
if ($Mode -eq 'Store') {
    if ([string]::IsNullOrWhiteSpace($PackageName) -or [string]::IsNullOrWhiteSpace($Publisher) -or
        [string]::IsNullOrWhiteSpace($PublisherDisplayName) -or $PackageName -eq $identity.Name -or
        $Publisher -eq $identity.Publisher -or $Publisher -eq 'CN=AppPublisher' -or $CertificateThumbprint) {
        throw 'Store mode requires the Partner Center package name, publisher and publisher display name. Omit CertificateThumbprint.'
    }
    $identity.Name = $PackageName
    $identity.Publisher = $Publisher
    $manifest.Package.Properties.PublisherDisplayName = $PublisherDisplayName
} elseif ($PackageName -or $Publisher -or $PublisherDisplayName -or -not $CertificateThumbprint) {
    throw 'Local mode uses the development identity and requires CertificateThumbprint.'
}

$version = (& $msbuild $project -nologo -getProperty:Version | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or $version -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected a three-part project Version.' }
$identity.Version = "$version.0"
if ($Mode -eq 'Local') {
    $certificate = Get-Item -LiteralPath "Cert:\CurrentUser\My\$CertificateThumbprint"
    if (-not $certificate.HasPrivateKey -or $certificate.Subject -ne $identity.Publisher) {
        throw "Use a code signing certificate with private key and subject '$($identity.Publisher)'."
    }
}

$work = Join-Path $output ([guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work -Force | Out-Null
$manifestPath = Join-Path $work 'Package.appxmanifest'
$manifest.Save($manifestPath)
$buildMode = if ($Mode -eq 'Store') { 'StoreUpload' } else { 'SideloadOnly' }
$sign = if ($Mode -eq 'Local') { 'true' } else { 'false' }
$properties = @(
    '-p:Distribution=Msix'
    "-p:MsixBuildMode=$Mode"
    '-p:Configuration=Release'
    '-p:Platform=x64'
    '-p:GenerateAppxPackageOnBuild=true'
    '-p:AppxBundle=Never'
    "-p:UapAppxPackageBuildMode=$buildMode"
    "-p:AppxPackageSigningEnabled=$sign"
    "-p:AppxPackageDir=$work/"
    "-p:DistributionManifest=$manifestPath"
)
if ($CertificateThumbprint) { $properties += "-p:PackageCertificateThumbprint=$CertificateThumbprint" }
if ($Mode -eq 'Store') {
    # StoreUpload can reuse the previous nested package when its SDK build directories are shared.
    $buildRoot = Join-Path (Join-Path $destination '.build') (Split-Path $work -Leaf)
    $properties += "-p:MsixBuildRoot=$buildRoot"
} elseif ($OutputDirectory) {
    $properties += "-p:MsixBuildRoot=$(Join-Path $destination '.build')"
}
& $msbuild $project -nologo -verbosity:minimal -restore @properties
if ($LASTEXITCODE -ne 0) { throw 'MSIX build failed.' }

$expected = if ($Mode -eq 'Store') { '*.msixupload' } else { '*.msix' }
$artifact = @(Get-ChildItem -LiteralPath $work -Recurse -File -Filter $expected)
if ($artifact.Count -ne 1) { throw "Expected exactly one $expected artifact." }

Add-Type -AssemblyName System.IO.Compression.FileSystem
$packagePath = $artifact[0].FullName
if ($Mode -eq 'Store') {
    $upload = [IO.Compression.ZipFile]::OpenRead($packagePath)
    try {
        $embedded = @($upload.Entries | Where-Object Name -Like '*.msix')
        if ($embedded.Count -ne 1) { throw 'The upload must contain exactly one MSIX.' }
        $packagePath = Join-Path $work 'upload-payload.zip'
        [IO.Compression.ZipFileExtensions]::ExtractToFile($embedded[0], $packagePath)
    } finally { $upload.Dispose() }
}
$archive = [IO.Compression.ZipFile]::OpenRead($packagePath)
try {
    $entries = $archive.Entries.FullName -replace '\\', '/'
    if ($entries -match '(^|/)TaskbarEntry/|(^|/)NcerTaskbar(Entry\.dll|Host\.exe)$') {
        throw 'The MSIX package contains experimental taskbar files.'
    }
    foreach ($required in 'NcerLauncher.exe', 'AppxManifest.xml', 'resources.pri', 'Assets/AppIcon.ico', 'Assets/AppIcon.png') {
        if ($entries -notcontains $required) { throw "Missing MSIX payload file: $required" }
    }
    if ($Mode -eq 'Local' -and $entries -notcontains 'AppxSignature.p7x') { throw 'Local MSIX signature is missing.' }
    $reader = [IO.StreamReader]::new($archive.GetEntry('AppxManifest.xml').Open())
    try { [xml]$actual = $reader.ReadToEnd() } finally { $reader.Dispose() }
    $actualIdentity = $actual.Package.Identity
    $languages = @($actual.Package.Resources.Resource.Language)
    if ($languages -notcontains 'en-US' -or $languages -notcontains 'zh-CN') {
        throw 'The MSIX manifest must declare en-US and zh-CN.'
    }
    if ($actualIdentity.Name -cne $identity.Name -or $actualIdentity.Publisher -cne $identity.Publisher -or
        $actualIdentity.Version -ne $identity.Version -or $actualIdentity.ProcessorArchitecture -ne 'x64') {
        throw 'The MSIX identity, version or architecture does not match the requested configuration.'
    }
    $pri = Join-Path $work 'resources.pri'
    [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('resources.pri'), $pri)
} finally {
    $archive.Dispose()
}

$resourceDump = Join-Path $work 'resources.xml'
& $makePri dump /if $pri /of $resourceDump | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Could not read the MSIX resource index.' }
$resourceIndex = Get-Content -LiteralPath $resourceDump -Raw
foreach ($resource in 'Files/MainWindow.xbf', 'Files/Controls/AppIcon.xbf') {
    if (-not $resourceIndex.Contains($resource)) { throw "Missing MSIX XAML resource: $resource" }
}
& (Join-Path $PSScriptRoot 'Test-LocalizationResources.ps1') -ResourceDumpPath $resourceDump

Write-Host "MSIX artifact: $($artifact[0].FullName)"
