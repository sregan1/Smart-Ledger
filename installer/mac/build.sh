#!/bin/bash
# Puts Smart Ledger together as a Mac app.  Runs on a Mac, after the screens are built (npm run build in web).
#   installer/mac/build.sh [folder to put it in]
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
out="${1:-$root/installer/Output}"
case "$(uname -m)" in arm64) runtime=osx-arm64 ;; *) runtime=osx-x64 ;; esac
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props")"
[ -f "$root/src/SmartLedger.Server/wwwroot/index.html" ] || { echo "The screens are missing.  Build them in web first." >&2; exit 1; }

app="$out/Smart Ledger.app"
rm -rf "$app"
mkdir -p "$app/Contents/MacOS"
dotnet publish "$root/src/SmartLedger.Server" -c Release -r "$runtime" --self-contained -p:DebugType=none -o "$app/Contents/MacOS"
# Settings for running from source don't belong on someone's computer.
rm -f "$app/Contents/MacOS/appsettings.Development.json"

# LSUIElement: it has no window of its own, so it stays out of the Dock.
cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>Smart Ledger</string>
  <key>CFBundleDisplayName</key><string>Smart Ledger</string>
  <key>CFBundleIdentifier</key><string>com.smartledger.app</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleExecutable</key><string>SmartLedger.Server</string>
  <key>LSMinimumSystemVersion</key><string>13.0</string>
  <key>LSUIElement</key><true/>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST

# Signed with no one's name.  Apple chips won't run a program that isn't signed at all.
codesign --force --deep --sign - "$app"
echo "$app"
