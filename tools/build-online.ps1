# Builds the multiplayer plugin (plugin\SolanaOnline.cpp) and puts it in mods\, which travels inside Solana.exe.
# It links against external\vicehook\build\ViceHook.lib, the import library of the ViceHook.dll in mods\
# (MIT source in external\vicehook; build it there with CMake when ViceHook itself changes).
# Usage: powershell -File tools\build-online.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$vs = 'C:\Program Files\Microsoft Visual Studio\18\Insiders'
if (-not (Test-Path "$vs\VC\Auxiliary\Build\vcvars64.bat")) { $vs = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools' }
$cmake = "$vs\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe"
$ninja = "$vs\Common7\IDE\CommonExtensions\Microsoft\CMake\Ninja\ninja.exe"
$source = Join-Path $root 'plugin'
$build = Join-Path $source 'build'
cmd /c "call `"$vs\VC\Auxiliary\Build\vcvars64.bat`" >nul && `"$cmake`" -S `"$source`" -B `"$build`" -G Ninja -DCMAKE_MAKE_PROGRAM=`"$ninja`" -DCMAKE_BUILD_TYPE=Release >nul && `"$cmake`" --build `"$build`""
if ($LASTEXITCODE -ne 0) { throw 'build of the plugin failed' }
& "$build\rendezvous_test.exe"
if ($LASTEXITCODE -ne 0) { throw 'rendezvous self-check failed' }
Copy-Item "$build\SolanaOnline.asi" (Join-Path $root 'mods') -Force
Copy-Item "$build\SolanaPresence.asi" (Join-Path $root 'mods') -Force
Write-Host "Done: $root\mods\SolanaOnline.asi"
