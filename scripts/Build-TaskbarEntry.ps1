param([string]$OutputDirectory = '')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts/taskbar-native' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$vswhere = "${env:ProgramFiles(x86)}/Microsoft Visual Studio/Installer/vswhere.exe"
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Install the Visual Studio C++ x64 build tools.' }
$msvc = Get-ChildItem "$vs/VC/Tools/MSVC" -Directory | Sort-Object Name -Descending | Select-Object -First 1
$sdkRoot = "${env:ProgramFiles(x86)}/Windows Kits/10"
$sdk = Get-ChildItem "$sdkRoot/Include" -Directory | Where-Object { Test-Path "$($_.FullName)/cppwinrt/winrt/base.h" } | Sort-Object Name -Descending | Select-Object -First 1
if (!$sdk) { throw 'Windows SDK with C++/WinRT headers is required.' }
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
$sources = @("$root/native/TaskbarEntry/Entry.cpp", "$root/native/TaskbarEntry/Entry.h", "$root/native/TaskbarEntry/Host.cpp", $PSCommandPath)
$newestSource = ($sources | Get-Item | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).LastWriteTimeUtc
$outputs = @("$OutputDirectory/NcerTaskbarEntry.dll", "$OutputDirectory/NcerTaskbarHost.exe")
if (@($outputs | Where-Object { !(Test-Path -LiteralPath $_) -or (Get-Item -LiteralPath $_).LastWriteTimeUtc -lt $newestSource }).Count -eq 0) { return }
$includes = @("/I$($msvc.FullName)/include") + @('ucrt', 'shared', 'um', 'winrt', 'cppwinrt' | ForEach-Object { "/I$($sdk.FullName)/$_" })
$libs = @("/LIBPATH:$($msvc.FullName)/lib/x64", "/LIBPATH:$sdkRoot/Lib/$($sdk.Name)/um/x64", "/LIBPATH:$sdkRoot/Lib/$($sdk.Name)/ucrt/x64", 'ole32.lib', 'oleaut32.lib', 'runtimeobject.lib', 'user32.lib', 'advapi32.lib', 'version.lib')
$compiler = "$($msvc.FullName)/bin/Hostx64/x64/cl.exe"
Push-Location $OutputDirectory
try {
    & $compiler /nologo /std:c++20 /EHsc /MT /W4 /O2 /utf-8 /DUNICODE /D_UNICODE @includes /LD "$root/native/TaskbarEntry/Entry.cpp" /Fe:NcerTaskbarEntry.dll /link '/EXPORT:DllGetClassObject,PRIVATE' '/EXPORT:DllCanUnloadNow,PRIVATE' @libs
    if ($LASTEXITCODE -ne 0) { throw 'Taskbar entry DLL build failed.' }
    & $compiler /nologo /std:c++20 /EHsc /MT /W4 /O2 /utf-8 /DUNICODE /D_UNICODE @includes "$root/native/TaskbarEntry/Host.cpp" /Fe:NcerTaskbarHost.exe /link @libs
    if ($LASTEXITCODE -ne 0) { throw 'Taskbar host build failed.' }
} finally { Pop-Location }
