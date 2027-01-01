#!/bin/bash
# Opens the Mac app for real, as a person would.  Only for a throwaway machine, such as GitHub's.
#   installer/mac/check.sh "path/to/Smart Ledger.app"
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

rm -rf "$app"
cp -R "$1" "$app" || fail 'copies into Applications'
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
sleep 15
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

launchctl bootout "$service"
rm -f "$HOME/Library/LaunchAgents/com.smartledger.server.plist"
echo 'The Mac app works.'
