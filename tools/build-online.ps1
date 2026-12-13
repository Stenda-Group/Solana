# Builds ViceHook (MIT source, external\vicehook), the LeonidaOnline.asi plugin and the LeonidaOnline.exe app.
# Output: dist\mods (what goes into the game's mods folder) and dist\LeonidaOnline.exe.
# Usage: powershell -File tools\build.ps1 [-NoApp] [-NoViceHook]
param([switch]$NoApp, [switch]$NoViceHook)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$vs = 'C:\Program Files\Microsoft Visual Studio\18\Insiders'
if (-not (Test-Path "$vs\VC\Auxiliary\Build\vcvars64.bat")) { $vs = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools' }
$cmake = "$vs\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe"
$ninja = "$vs\Common7\IDE\CommonExtensions\Microsoft\CMake\Ninja\ninja.exe"

function Build-CMake($source) {
    $build = Join-Path $source 'build'
    $line = "call `"$vs\VC\Auxiliary\Build\vcvars64.bat`" >nul && `"$cmake`" -S `"$source`" -B `"$build`" -G Ninja -DCMAKE_MAKE_PROGRAM=`"$ninja`" -DCMAKE_BUILD_TYPE=Release >nul && `"$cmake`" --build `"$build`" --target $($args -join ' ')"
    cmd /c $line
    if ($LASTEXITCODE -ne 0) { throw "build of $source failed" }
}

$vh = Join-Path $root 'external\vicehook'
if (-not $NoViceHook) { Write-Host '== ViceHook'; Build-CMake $vh ViceHook ViceMenu }
Write-Host '== LeonidaOnline.asi'
Build-CMake (Join-Path $root 'plugin') LeonidaOnline

$mods = Join-Path $root 'dist\mods'
New-Item -ItemType Directory -Force $mods | Out-Null
Copy-Item "$vh\build\ViceHook.dll", "$vh\build\ViceMenu.asi", (Join-Path $root 'plugin\build\LeonidaOnline.asi') $mods -Force

if (-not $NoApp) {
    Write-Host '== LeonidaOnline.exe'
    dotnet publish (Join-Path $root 'app\LeonidaOnline.csproj') -c Release -o (Join-Path $root 'dist') --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'build of LeonidaOnline.exe failed' }
}
Write-Host "Done: $root\dist"
