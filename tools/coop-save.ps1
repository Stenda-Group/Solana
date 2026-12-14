# Builds Solana's multiplayer reference save, server\download\coop-save.zip, from one save container, in the
# shape Saves.Pack writes (the container's folder, then what it holds). Then: bash server/tools/deployer.sh download/coop-save.zip
# Default: the 100 % save chosen for Solana, the manual save of LarpCity's "data-leonida" profile.
# (Windows PowerShell reads this file as ANSI: no accented letter in it, the path is built from where Solana is.)
param([string]$Container = '')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$root = Split-Path $PSScriptRoot
if (-not $Container) { $Container = Join-Path (Split-Path $root) 'Larp\data-leonida\7952987A\saves\0009000000000001\00000000-0000-0000-0000-00007952987a\SARC0001~f3a9b5e1a0576e49' }
$out = Join-Path (New-Item (Join-Path $root 'server\download') -ItemType Directory -Force) 'coop-save.zip'
if (Test-Path $out) { Remove-Item $out }
$name = Split-Path $Container -Leaf
$zip = [IO.Compression.ZipFile]::Open($out, 'Create')
try {
    foreach ($file in Get-ChildItem $Container -File -Recurse) {
        $entry = $name + '/' + $file.FullName.Substring($Container.Length + 1).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $entry)
    }
} finally { $zip.Dispose() }
"$out ($((Get-Item $out).Length) bytes)"
