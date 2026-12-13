# Builds, tests and packs a ViceHook release; with -Publish also tags, pushes and makes the GitHub release.
#
#   pwsh tools/release.ps1 0.6.0             build, test, stage\ and ViceHook-0.6.0-windows-x64.zip (+ .sha256)
#   pwsh tools/release.ps1 0.6.0 -Publish    then tag v0.6.0, push, and gh release create with
#                                            docs/release-notes/0.6.0.md as the notes
#
# Needs: Visual Studio 2022 (C++), CMake, Python, git, and gh signed in for -Publish. The site mirror is not done
# here: the steps for projects.ethanaldrich.net are printed at the end.
param([Parameter(Mandatory)][string]$Version, [switch]$Publish)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot)

function Run([string]$what) {
    Write-Host "> $what $args"
    & $what @args
    if ($LASTEXITCODE) { throw "$what failed ($LASTEXITCODE)" }
}

if ($Version -notmatch '^(\d+)\.(\d+)\.(\d+)$') { throw "the version is X.Y.Z, such as 0.6.0" }
$hex = '0x{0:X2}{1:X2}{2:X2}' -f [int]$Matches[1], [int]$Matches[2], [int]$Matches[3]
if (-not (Select-String -Path src/core.cpp -SimpleMatch -Quiet "kHookVersion = $hex;")) {
    throw "src/core.cpp: kHookVersion is not $hex ($Version)"
}
if (git status --porcelain --untracked-files=no) { throw "commit or stash the changes first: a release is built from a commit" }
$notes = "docs/release-notes/$Version.md"
if ($Publish -and -not (Test-Path $notes)) { throw "write $notes first (the GitHub release text)" }

Run cmake -S . -B build -G "Visual Studio 17 2022" -A x64
Run cmake --build build --config Release
Run build\Release\selftest.exe
Run build\Release\settingstest.exe
Run build\Release\reloadtest.exe build\Release\testplugin.asi
Run build\Release\overlaytest.exe assets\social-preview.png build\overlaytest.png
Run python tools/langcheck.py

if (Test-Path stage) { Remove-Item stage -Recurse -Force }
Run cmake --install build --config Release --prefix stage
$zip = "ViceHook-$Version-windows-x64.zip"
Compress-Archive -Path stage\* -DestinationPath $zip -Force
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
[IO.File]::WriteAllText("$PWD\$zip.sha256", "$hash *$zip`n")
Write-Host "$zip  sha256 $hash"

if ($Publish) {
    Run git tag -a "v$Version" -m "ViceHook $Version"
    Run git push origin HEAD
    Run git push origin "v$Version"
    Run gh release create "v$Version" $zip "$zip.sha256" --title "ViceHook $Version" --notes-file $notes
}

Write-Host @"

Site mirror (projects.ethanaldrich.net, from that repo; see its README):
  PYTHON=python ./fetch-release.sh vicehook 0x000NULL/vicehook v$Version
  edit site/vicehook/CHANGELOG.txt (the new line's summary) and site/vicehook/README (status, download)
  python feedgen.py site https://projects.ethanaldrich.net ; python indexgen.py site https://projects.ethanaldrich.net
  minisign both feeds, python -m pytest -q tests, deploy (tar over ssh), ./indexnow.sh, compare the live sha256
"@
