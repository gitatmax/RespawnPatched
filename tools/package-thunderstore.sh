#!/usr/bin/env bash
# Build the mod and package it as a Thunderstore-ready zip:
#
#   dist/thunderstore/<ModName>-<version>.zip
#
# The zip contains, at its root, exactly what Thunderstore expects:
#   manifest.json, README.md, icon.png, CHANGELOG.md (if present),
#   plus the plugin files staged by the build under plugins/<ModName>/.
#
# The plugin files are nested under plugins/ because r2modman and the
# Thunderstore Mod Manager flatten any other subfolder on install, which
# would dump a sounds/ folder's files next to the DLL. Under plugins/ the
# tree is kept.
#
# Usage:
#   ./tools/package-thunderstore.sh              # build + package
#   SKIP_BUILD=1 ./tools/package-thunderstore.sh # package existing dist/ output
set -euo pipefail
cd "$(dirname "$0")/.."

# The mod is named after its project file: src/<ModName>.csproj.
csproj=$(ls src/*.csproj)
mod=$(basename "$csproj" .csproj)

if [[ "${SKIP_BUILD:-0}" != 1 ]]; then
  dotnet build src -c Release
fi

if [[ ! -d "dist/$mod" ]]; then
  echo "error: dist/$mod not found — run 'dotnet build src -c Release' first" >&2
  exit 1
fi

version=$(sed -n 's/.*"version_number": *"\([^"]*\)".*/\1/p' manifest.json)
if [[ -z "$version" ]]; then
  echo "error: could not read version_number from manifest.json" >&2
  exit 1
fi

# The csproj <Version> and manifest version_number must stay in sync —
# Thunderstore versions the package by the manifest, players see the
# assembly version in logs.
csproj_version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$csproj")
if [[ -n "$csproj_version" && "$csproj_version" != "$version" ]]; then
  echo "error: version mismatch — $csproj has $csproj_version, manifest.json has $version" >&2
  exit 1
fi

stage="dist/thunderstore/$mod"
rm -rf "$stage"
mkdir -p "$stage"
cp manifest.json README.md icon.png "$stage/"
if [[ -f CHANGELOG.md ]]; then
  cp CHANGELOG.md "$stage/"
fi
mkdir -p "$stage/plugins/$mod"
cp -R "dist/$mod/." "$stage/plugins/$mod/"

out="dist/thunderstore/$mod-$version.zip"
rm -f "$out"
if command -v zip >/dev/null 2>&1; then
  (cd "$stage" && zip -qr "../$mod-$version.zip" .)
else
  # Git Bash on Windows has no zip; tools/zip-dir.ps1 writes the same
  # forward-slash entry names zip does.
  powershell -NoProfile -ExecutionPolicy Bypass -File tools/zip-dir.ps1 \
    "$(cygpath -w "$stage")" "$(cygpath -w "$out")"
fi
echo "Packaged -> $out"
