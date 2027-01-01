#!/bin/bash
# Opens the Mac app for real, as a person would.  Only for a throwaway machine, such as GitHub's.
#   installer/mac/check.sh path/to/SmartLedger-Mac-Apple.dmg
set -uo pipefail
[ -n "${CI:-}" ] || { echo 'This changes the computer it runs on, so it only runs in CI.' >&2; exit 1; }

app="/Applications/Smart Ledger.app"
data="$HOME/Library/Application Support/SmartLedger"
log="$HOME/Library/Logs/SmartLedger.log"
service="gui/$(id -u)/com.smartledger.server"

fail() {
    echo "FAILED  $1"
    echo '--- log'; tail -60 "$log" 2>/dev/null
    echo '--- service'; launchctl print "$service" 2>&1 | head -40
    echo '--- processes'; pgrep -fl SmartLedger
    exit 1
}
ok() { echo "ok    $1"; }
process() { launchctl print "$service" 2>/dev/null | sed -n 's/^[[:space:]]*pid = //p' | head -1; }
# The copy that's running now, once it has said where it is.
wait_for() {
    for _ in $(seq 120); do
        port="$(sed -n 1p "$data/port" 2>/dev/null)"
        [ -n "$port" ] && [ "$(sed -n 2p "$data/port")" = "$(process)" ] && curl -sf "http://localhost:$port/api/health" > /dev/null && return 0
        sleep 0.5
    done
    return 1
}

# From the download, as a person would drag it.
disk="$(mktemp -d)"
hdiutil verify -quiet "$1" || fail 'has a whole download'
# It can be busy for a moment after being made.
for _ in 1 2 3 4 5 6; do hdiutil attach "$1" -nobrowse -readonly -mountpoint "$disk" && break; sleep 5; done
[ -d "$disk/Smart Ledger.app" ] || fail 'opens the download'
[ "$(readlink "$disk/Applications")" = /Applications ] || fail 'has somewhere to drag it'
rm -rf "$app"
cp -R "$disk/Smart Ledger.app" "$app" || fail 'copies into Applications'
codesign --verify --deep --strict "$app" || fail 'is whole after copying'
[ -s "$app/Contents/Resources/SmartLedger.icns" ] || fail 'has its icon'
grep -q 'Liberation Sans' "$app/Contents/MacOS/THIRD-PARTY-NOTICES.txt" && [ -s "$app/Contents/MacOS/LICENSE.txt" ] || fail 'has its licenses'
ok 'installs from the download'
# A folder someone left open to everyone.
mkdir -p "$data" && chmod 755 "$data"
# Someone else already has the usual port, as a second person on the same Mac would.
python3 -c 'import socket,time; s=socket.socket(); s.bind(("127.0.0.1",5185)); s.listen(); time.sleep(600)' &
blocker=$!
trap 'kill $blocker 2>/dev/null' EXIT
sleep 1

open -a "$app" || fail 'opens'
wait_for || fail 'answers'
ok 'answers'
[ "$port" != 5185 ] || fail 'moves off a port that is taken'
ok "moves off a port that is taken (using $port)"
curl -sf "http://localhost:$port/" | grep -q '<title>Smart Ledger' || fail 'shows its page'
ok 'shows its page'
curl -sf "http://localhost:$port/api/session" | grep -q '"onMac":true' || fail 'knows it is on a Mac'
ok 'knows it is on a Mac'
grep -q '<string>background</string>' "$HOME/Library/LaunchAgents/com.smartledger.server.plist" || fail 'is set to start at sign-in'
ok 'is set to start at sign-in'
[ "$(stat -f %Lp "$data")" = 700 ] || fail "closes the folder for the books ($(stat -f %Lp "$data"))"
ok 'closes the folder for the books'
[ "$(stat -f %Lp "$data/company.db")" = 600 ] || fail "keeps the books private ($(stat -f %Lp "$data/company.db"))"
ok 'keeps the books private'
grep -q lockedWithKeychain "$data"/keys/*.xml || fail 'locks its keys with the keychain'
ok 'locks its keys with the keychain'
others="$(lsof -nP -a -p "$(process)" -iTCP -sTCP:LISTEN | awk 'NR>1 {print $9}' | grep -vE '^(127\.0\.0\.1|\[::1\]):')"
[ -z "$others" ] || fail "listens only to this computer ($others)"
ok 'listens only to this computer'

first="$(process)"
open -a "$app" || fail 'opens again'
sleep 5
[ "$(process)" = "$first" ] || fail 'leaves the running copy alone when opened again'
ok 'leaves the running copy alone when opened again'

# Stopped on request, it stays stopped.  Opening it brings it back.
kill "$first"
for _ in $(seq 20); do [ -z "$(process)" ] && break; sleep 1; done
[ -z "$(process)" ] || fail 'stops when asked, with a browser open'
# The Mac would start it again within 10 seconds if it were going to.
sleep 14
[ -z "$(process)" ] || fail 'stays stopped after being asked to stop'
ok 'stays stopped after being asked to stop'
open -a "$app" || fail 'opens after stopping'
wait_for || fail 'starts again when opened'
ok 'starts again when opened'

# Stopped by a crash, the Mac starts it again.
first="$(process)"
kill -9 "$first"
for _ in $(seq 60); do now="$(process)"; [ -n "$now" ] && [ "$now" != "$first" ] && break; sleep 1; done
wait_for || fail 'comes back after a crash'
ok 'comes back after a crash'

# Set up a company, so there's something to lose.
jar="$(mktemp)"
send() {
    token="$(curl -sf -b "$jar" -c "$jar" "http://localhost:$port/api/session" | python3 -c 'import json,sys; print(json.load(sys.stdin)["token"])')"
    curl -sf -b "$jar" -c "$jar" -X "$1" -H "X-SmartLedger-Token: $token" -H 'Content-Type: application/json' -d "$3" "http://localhost:$port$2"
}
send POST /api/setup '{"companyName":"Check Co","booksBegin":"2027-01-01","userName":"owner","password":"correct horse battery"}' > /dev/null || fail 'sets up a company'
send PUT /api/backup-copy "{\"folder\":\"$HOME/Copies/Smart Ledger backups\",\"isLocked\":true,\"password\":\"four quiet words here\"}" > /dev/null || fail 'copies a backup to another folder'
[ "$(ls "$HOME/Copies/Smart Ledger backups" | grep -c locked.slbackup)" = 1 ] || fail 'leaves one copy there'
ok 'copies backups to another folder'

# Every page, in the browser most Macs use.
sudo safaridriver --enable
node "$(dirname "$0")/safari.mjs" "http://localhost:$((port + 1))" "${PICTURES:-}" || safari=failed

# Updated by dragging a newer one over it, without opening it.
first="$(process)"
sed -i '' 's:<key>CFBundleShortVersionString</key><string>:&9:' "$app/Contents/Info.plist"
codesign --force --deep --sign - "$app" 2> /dev/null
for _ in $(seq 60); do now="$(process)"; [ -n "$now" ] && [ "$now" != "$first" ] && break; sleep 1; done
[ -n "$now" ] && [ "$now" != "$first" ] && wait_for || fail 'takes over after being replaced'
ok 'takes over after being replaced'
curl -sf -b "$jar" "http://localhost:$port/api/company" | grep -q 'Check Co' || fail 'keeps the books, and who is signed in'
ok 'keeps the books, and who is signed in'
curl -sf -b "$jar" "http://localhost:$port/api/backup-copy" | grep -q '"needsPassword":false' || fail 'can still read its saved passwords'
ok 'can still read its saved passwords'

# An old version that's still running gives way when the new one is opened.
first="$(process)"
printf '%s\n%s\n0.0.1\n' "$port" "$first" > "$data/port"
open -a "$app" || fail 'opens the new version'
for _ in $(seq 60); do now="$(process)"; [ -n "$now" ] && [ "$now" != "$first" ] && break; sleep 1; done
[ -n "$now" ] && [ "$now" != "$first" ] && wait_for || fail 'replaces an old version that is still running'
ok 'replaces an old version that is still running'

# Thrown away.
mv "$app" "$HOME/.Trash/" || fail 'moves to the Trash'
for _ in $(seq 60); do [ -z "$(process)" ] && break; sleep 1; done
[ -z "$(process)" ] && [ ! -f "$HOME/Library/LaunchAgents/com.smartledger.server.plist" ] || fail 'stops for good when thrown away'
ok 'stops for good when thrown away'
[ -s "$data/company.db" ] || fail 'leaves the books alone'
ok 'leaves the books alone'
hdiutil detach "$disk" > /dev/null
# Kept for last, so the rest is checked either way.
[ -z "${safari:-}" ] || { echo 'FAILED  works in Safari'; exit 1; }
echo 'The Mac app works.'
