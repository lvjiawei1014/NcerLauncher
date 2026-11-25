[CmdletBinding()]
param(
    [ValidateSet('all','zh-CN','en-US')] [string]$Language = 'all',
    [ValidateSet('all','open','search','folder','display','appearance')] [string]$Shot = 'all',
    [ValidateSet('All','Capture','Render')] [string]$Stage = 'All',
    [string]$FfmpegDirectory,
    [string]$WorkDirectory = (Join-Path $env:TEMP 'NcerLauncher-store-trailer'),
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/store-trailer'),
    [string]$Python = 'python'
)
$ErrorActionPreference = 'Stop'
$work = [IO.Path]::GetFullPath($WorkDirectory)
$output = [IO.Path]::GetFullPath($OutputDirectory)
$sources = Join-Path $PSScriptRoot 'store-trailer'
$project = Join-Path $PSScriptRoot '../NcerLauncher/NcerLauncher.csproj'
$build = Join-Path $work 'build'
$languages = if ($Language -eq 'all') { 'zh-CN','en-US' } else { $Language }

function Find-MediaTool([string]$Name) {
    if ($FfmpegDirectory) { return (Get-Item -LiteralPath (Join-Path $FfmpegDirectory "$Name.exe")).FullName }
    return (Get-Command "$Name.exe" -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
}

$ffmpeg = Find-MediaTool ffmpeg
$ffprobe = Find-MediaTool ffprobe
$encoders = & $ffmpeg -hide_banner -encoders 2>&1 | Out-String
if ($LASTEXITCODE -ne 0 -or $encoders -notmatch '\blibx264\b' -or $encoders -notmatch '\baac\b') {
    throw 'FFmpeg with libx264 and AAC encoders is required.'
}
& $ffprobe -version | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'ffprobe is unavailable.' }
& $Python -c 'from PIL import Image, ImageFont; assert hasattr(Image, "Resampling")'
if ($LASTEXITCODE -ne 0) { throw 'Python 3.10+ with Pillow 9.1+ is required.' }
if ($Stage -ne 'Render') {
    if ((& $ffmpeg -hide_banner -filters 2>&1 | Out-String) -notmatch '\bddagrab\b') {
        throw 'Desktop recording needs an FFmpeg build with the ddagrab filter.'
    }
    & dotnet build $project -p:Platform=x64 -p:StoreTrailer=true "-p:OutDir=$build" -v:q
    if ($LASTEXITCODE -ne 0) { throw 'Media build failed.' }
}
foreach ($locale in $languages) {
    if ($Stage -ne 'Render') {
        & $Python -B (Join-Path $sources 'capture.py') (Join-Path $build 'NcerLauncher.exe') $work $locale $Shot $ffmpeg
        if ($LASTEXITCODE -ne 0) { throw "Capture failed for $locale. See the shot and error above." }
    }
    if ($Stage -ne 'Capture') {
        & $Python -B (Join-Path $sources 'render.py') $work $output $locale $ffmpeg $ffprobe
        if ($LASTEXITCODE -ne 0) { throw "Composition or verification failed for $locale." }
        Write-Output (Join-Path $output "$locale/NcerLauncher.mp4")
    }
}

