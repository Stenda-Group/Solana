# Publishes the version written in app\Solana.csproj (<Version>): dist\Solana.exe and its version.json go to
# https://stenda.fr/apps/solana/download/, where every installed Solana looks for its update at start.
#   powershell -ExecutionPolicy Bypass -File tools\release.ps1
# Raise <Version> first. Whatever is not committed yet goes into a "Release vX.Y.Z" commit.
# shortcut: never run yet (nothing is published); the upload has 120 s per file (deployer.sh), raise it there
# if a 50 MB exe does not fit on this line.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'dist\Solana.exe'
if ((Get-Content (Join-Path $root 'app\Solana.csproj') -Raw) -notmatch '<Version>(\d+\.\d+\.\d+)</Version>') { throw 'No <Version> in the csproj.' }
$version = $Matches[1]; $tag = "v$version"
Set-Location $root
if (git tag --list $tag) { throw "$tag is already published: raise <Version> in app\Solana.csproj." }

& (Join-Path $PSScriptRoot 'build.ps1') | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
$report = Join-Path $env:TEMP 'solana-release-selftest.txt'
$test = Start-Process $exe -ArgumentList '--self-test', "`"$report`"" -Wait -PassThru
if ($test.ExitCode -ne 0) { throw "The self-test failed: $report" }

# The exe first, its description last: a Solana that reads version.json must find the file it names.
$download = New-Item (Join-Path $root 'server\download') -ItemType Directory -Force
Copy-Item $exe $download -Force
$feed = [ordered]@{ version = $version; url = 'https://stenda.fr/apps/solana/download/Solana.exe'
    sha256 = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower(); size = (Get-Item $exe).Length }
[IO.File]::WriteAllText((Join-Path $download 'version.json'), ($feed | ConvertTo-Json), [Text.UTF8Encoding]::new($false))
foreach ($file in 'download/Solana.exe', 'download/version.json') {
    bash (Join-Path $root 'server\tools\deployer.sh') $file
    if ($LASTEXITCODE -ne 0) { throw "$file was not published." }
}

git add -A
if (git status --porcelain) { git commit -q -m "Release $tag" }
git tag $tag
git push -q origin main $tag
if ($LASTEXITCODE -ne 0) { throw 'The push failed.' }
"$tag published."
