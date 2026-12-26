# Builds the Discord card's plugin (plugin\SolanaPresence.cpp) and LarpMoreBetter's ultrawide one (plugin\SolanaWide.cpp)
# and puts them in mods\, which travels inside Solana.exe.
# It links against external\vicehook\build\ViceHook.lib, the import library of the ViceHook.dll built here too.
# Usage: powershell -File tools\build-presence.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$vs = 'C:\Program Files\Microsoft Visual Studio\18\Insiders'
if (-not (Test-Path "$vs\VC\Auxiliary\Build\vcvars64.bat")) { $vs = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools' }
$cmake = "$vs\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe"
$ninja = "$vs\Common7\IDE\CommonExtensions\Microsoft\CMake\Ninja\ninja.exe"
# ViceHook 0.9.1, with Solana's patches (external\vicehook: see the "Solana patch" comments). CMake fetches
# MinHook and Lua the first time; later builds only rebuild what changed.
$vh = Join-Path $root 'external\vicehook'
cmd /c "call `"$vs\VC\Auxiliary\Build\vcvars64.bat`" >nul && `"$cmake`" -S `"$vh`" -B `"$vh\build`" -G Ninja -DCMAKE_MAKE_PROGRAM=`"$ninja`" -DCMAKE_BUILD_TYPE=Release >nul && `"$cmake`" --build `"$vh\build`" --target ViceHook ViceMenu"
if ($LASTEXITCODE -ne 0) { throw 'build of ViceHook failed' }
Copy-Item "$vh\build\ViceHook.dll" (Join-Path $root 'mods') -Force
$source = Join-Path $root 'plugin'
$build = Join-Path $source 'build'
cmd /c "call `"$vs\VC\Auxiliary\Build\vcvars64.bat`" >nul && `"$cmake`" -S `"$source`" -B `"$build`" -G Ninja -DCMAKE_MAKE_PROGRAM=`"$ninja`" -DCMAKE_BUILD_TYPE=Release >nul && `"$cmake`" --build `"$build`""
if ($LASTEXITCODE -ne 0) { throw 'build of the plugin failed' }
Copy-Item "$build\SolanaPresence.asi", "$build\SolanaWide.asi" (Join-Path $root 'mods') -Force
Write-Host "Done: $root\mods"
