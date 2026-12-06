# Builds the mod and makes dist\<slug>-<version>.zip: the plugin files plus README.md.
# Usage:  .\pack.ps1
$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
$pac = Get-Content (Join-Path $dir 'pac.json') -Raw | ConvertFrom-Json

# manifest.json is what Thunderstore reads, so it has to name the same version.
$manifest = Get-Content (Join-Path $dir 'manifest.json') -Raw | ConvertFrom-Json
if ($manifest.version_number -ne $pac.version) { throw "pac.json says $($pac.version) but manifest.json says $($manifest.version_number). Fix one of them." }

$zip = Join-Path $dir "dist\$($pac.slug)-$($pac.version).zip"
if (Test-Path $zip) { throw "$zip already exists. Releases cannot be replaced, so bump the version." }

# The build stages the plugin folder (the DLL and anything shipped beside it) next to pac.dll.
dotnet build (Join-Path $dir 'src') -c Release --nologo -v q
if ($LASTEXITCODE) { throw 'The build failed.' }

$dll = Join-Path $dir $pac.dll
if (-not (Test-Path $dll)) { throw "Missing $dll" }
$built = (Get-Item $dll).VersionInfo.FileVersion
if (-not $built.StartsWith($pac.version)) { throw "pac.json says $($pac.version) but the DLL is $built. Fix the version in the .csproj or in pac.json." }

# Written entry by entry so folder names use forward slashes, which Compress-Archive on Windows PowerShell does not do.
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$stage = (Resolve-Path (Split-Path $dll)).Path.TrimEnd('\')
$out = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
  $add = { param($file, $name) [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($out, $file, $name, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null }
  Get-ChildItem -Path $stage -Recurse -File | ForEach-Object { & $add $_.FullName $_.FullName.Substring($stage.Length + 1).Replace('\', '/') }
  & $add (Join-Path $dir 'README.md') 'README.md'
} finally {
  $out.Dispose()
}
"Packed $zip"
"SHA-256 " + (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
