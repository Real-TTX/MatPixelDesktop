#!/bin/sh
# Writes matpixel-update.json for the packages in a folder: MatPixel itself and MatLauncher find new versions by it, and MatLauncher asks what installer.json offers.
#   scripts/write-manifest.sh <folder> <version> <channel> <build number>
set -eu
installer="$(cat "$(dirname "$0")/../src/MatPixelDesktop.Core/installer.json")"
cd "$1"
sum() { sha256sum "$1" | cut -d' ' -f1; }
for file in MatPixelSetup.exe MatPixel-macOS-arm64.zip MatPixel-macOS-x64.zip MatPixel-macOS-arm64.dmg MatPixel-macOS-x64.dmg MatPixel-linux-x64.tar.gz; do [ -s "$file" ] || { echo "$file is missing" >&2; exit 1; }; done
cat > matpixel-update.json <<JSON
{
  "version": "$2",
  "channel": "$3",
  "buildNumber": $4,
  "setup": "MatPixelSetup.exe",
  "sha256": "$(sum MatPixelSetup.exe)",
  "publishedAt": "$(date -u +%Y-%m-%dT%H:%M:%SZ)",
  "installer": $installer,
  "packages": {
    "win-x64": { "file": "MatPixelSetup.exe", "sha256": "$(sum MatPixelSetup.exe)" },
    "osx-arm64": { "file": "MatPixel-macOS-arm64.zip", "sha256": "$(sum MatPixel-macOS-arm64.zip)" },
    "osx-x64": { "file": "MatPixel-macOS-x64.zip", "sha256": "$(sum MatPixel-macOS-x64.zip)" },
    "linux-x64": { "file": "MatPixel-linux-x64.tar.gz", "sha256": "$(sum MatPixel-linux-x64.tar.gz)" }
  }
}
JSON
jq -e . matpixel-update.json
