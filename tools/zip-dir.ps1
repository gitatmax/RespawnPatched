# Zip a directory's contents with forward-slash entry names, the way `zip -r`
# does. Used by package-thunderstore.sh on Windows, where Git Bash has no zip
# and .NET's ZipFile::CreateFromDirectory writes backslashes that Thunderstore
# and the mod managers can't unpack into folders.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools/zip-dir.ps1 <dir> <out.zip>
param(
    [Parameter(Mandatory = $true)][string]$Dir,
    [Parameter(Mandatory = $true)][string]$Out
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$Dir = (Resolve-Path $Dir).Path.TrimEnd('\')
if (Test-Path $Out) { Remove-Item $Out -Force }

$zip = [System.IO.Compression.ZipFile]::Open($Out, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    Get-ChildItem -Path $Dir -Recurse -File | ForEach-Object {
        $rel = $_.FullName.Substring($Dir.Length + 1).Replace('\', '/')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $zip, $_.FullName, $rel,
            [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
}
finally {
    $zip.Dispose()
}
