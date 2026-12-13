# Builds dist\Solana.exe: the whole program in one file (.NET included), with nothing beside it.
# Needs the .NET 9 SDK.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'dist'
# The intermediate build (an exe surrounded by DLLs) is kept out of the project: the only exe here is dist's.
$work = Join-Path $env:TEMP 'Solana-build'
# A Solana still open from dist keeps running: its exe steps aside, as for an update (deleted at its next start).
$exe = Join-Path $dist 'Solana.exe'
if (Test-Path $exe) {
    Remove-Item "$exe.old" -Force -ErrorAction SilentlyContinue
    # Still there: the open Solana is the one set aside by an earlier build, so this exe is free.
    if (Test-Path "$exe.old") { Remove-Item $exe -Force } else { Move-Item $exe "$exe.old" -Force }
}
dotnet publish (Join-Path $root 'app\Solana.csproj') -c Release -o $dist --artifacts-path $work --nologo -v q
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Get-ChildItem $dist -File | Where-Object Name -ne 'Solana.exe' | Remove-Item -ErrorAction SilentlyContinue
# What an older build left in the project, unless a launcher is still running from there.
$old = Join-Path $root 'app\bin'
if (-not (Get-Process Solana -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$old\*" })) {
    Remove-Item $old, (Join-Path $root 'app\obj') -Recurse -Force -ErrorAction SilentlyContinue
}
Get-Item (Join-Path $dist 'Solana.exe') | Select-Object Name, Length, LastWriteTime
