#!/bin/bash
# Makes the Mac app, and the file people download.  Runs on a Mac, after the screens are built (npm run build in web).
# It fits the kind of Mac that runs this.
#   installer/mac/build.sh [folder to put it in]
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
out="${1:-$root/installer/Output}"
case "$(uname -m)" in arm64) runtime=osx-arm64; chip=Apple ;; *) runtime=osx-x64; chip=Intel ;; esac
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props")"
[ -f "$root/src/SmartLedger.Server/wwwroot/index.html" ] || { echo "The screens are missing.  Build them in web first." >&2; exit 1; }

app="$out/Smart Ledger.app"
rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
dotnet publish "$root/src/SmartLedger.Server" -c Release -r "$runtime" --self-contained -p:DebugType=none -o "$app/Contents/MacOS"
# Settings for running from source don't belong on someone's computer.
rm -f "$app/Contents/MacOS/appsettings.Development.json"
pwsh -NoProfile -File "$root/installer/notices.ps1" "$app/Contents/MacOS"

icons="$(mktemp -d)/SmartLedger.iconset"
mkdir -p "$icons"
for size in 16 32 128 256 512; do
    sips -z $size $size "$root/installer/mac/icon.png" --out "$icons/icon_${size}x${size}.png" > /dev/null
    sips -z $((size * 2)) $((size * 2)) "$root/installer/mac/icon.png" --out "$icons/icon_${size}x${size}@2x.png" > /dev/null
done
iconutil -c icns "$icons" -o "$app/Contents/Resources/SmartLedger.icns"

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
  <key>CFBundleIconFile</key><string>SmartLedger</string>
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
codesign --verify --deep --strict "$app"

# The download: the app beside a shortcut to Applications, ready to drag across.
disk="$(mktemp -d)"
cp -R "$app" "$disk/"
ln -s /Applications "$disk/Applications"
download="$out/SmartLedger-Mac-$chip.dmg"
rm -f "$download"
# macOS sometimes says this is busy, for no lasting reason.
for try in 1 2 3; do
    hdiutil create -volname "Smart Ledger" -srcfolder "$disk" -format UDZO -ov "$download" && break
    [ $try = 3 ] && exit 1
    sleep 5
done
echo "$download"
