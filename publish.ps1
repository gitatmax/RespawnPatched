# Publishes a release on GitHub: tags v<version> and attaches the zip made by pack.ps1.
# Pacmax lists this mod from the GitHub repository, so a release here is what its page offers and what the Pacmax app installs.
# Needs the GitHub CLI, signed in:  winget install GitHub.cli   then   gh auth login
# Usage:  .\publish.ps1
param(
  [string]$Site = 'https://pacmax.org'
)
$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
$pac = Get-Content (Join-Path $dir 'pac.json') -Raw | ConvertFrom-Json
$zip = Join-Path $dir "dist\$($pac.slug)-$($pac.version).zip"
if (-not (Test-Path $zip)) { throw "Missing $zip. Run .\pack.ps1 first." }
$tag = "v$($pac.version)"

$repo = (git -C $dir remote get-url origin) -replace '^git@github\.com:', 'https://github.com/' -replace '\.git$', ''
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
  throw "The GitHub CLI is not installed. Install it with 'winget install GitHub.cli' and sign in with 'gh auth login', or make the release by hand: open $repo/releases/new?tag=$tag and attach $zip."
}

# The tag is made on GitHub, so it can only point at a commit that is there, and the README people read should be the one in the zip.
if (git -C $dir status --porcelain) { throw 'Commit your changes first, so the release matches the repository.' }
git -C $dir fetch --quiet origin
$head = git -C $dir rev-parse HEAD
if (-not (git -C $dir branch -r --contains $head)) { throw 'Push your commits first. The release is tagged on GitHub.' }

$notes = New-TemporaryFile
[IO.File]::WriteAllText($notes.FullName, [string]$pac.changelog, (New-Object Text.UTF8Encoding $false))
Push-Location $dir
try {
  gh release create $tag $zip --title "$($pac.name) $($pac.version)" --notes-file $notes.FullName --target $head
  $code = $LASTEXITCODE
} finally {
  Pop-Location
  Remove-Item $notes.FullName
}
if ($code) { throw "GitHub did not make release $tag. If it already exists, bump the version in pac.json: a release is not replaced." }

"Release $tag is on GitHub."
"Pacmax reads it within a few hours. To show it now, open $Site/t/$($pac.tool)/$($pac.slug)/manage and press Refresh from GitHub now."
