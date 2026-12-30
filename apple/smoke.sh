#!/bin/bash
# Tests run only on a clean hosted Mac, without a campus account or a saved network.
set -euo pipefail
cd "$(dirname "$0")"
work="$PWD/build"
mkdir -p "$work/smoke"

"$work/macosx/HaitNet.app/Contents/MacOS/HaitNet" &
app_pid=$!
sleep 5
kill -0 "$app_pid"
kill -TERM "$app_pid"
wait "$app_pid" || true
echo "macOS app started and remained running."

udid=$(xcrun simctl list devices available -j | python3 -c '
import json,sys
devices=json.load(sys.stdin)["devices"]
phones=[d for r in sorted(devices,reverse=True) if "iOS-" in r for d in devices[r] if d["name"].startswith("iPhone")]
print(next((d for d in phones if d["name"].endswith(" Pro")),phones[0])["udid"])')
xcrun simctl bootstatus "$udid" -b
xcodebuild -quiet -project HaitNet.xcodeproj -target HaitNet-iOS -configuration Release \
    -sdk iphonesimulator ARCHS="$(uname -m)" ONLY_ACTIVE_ARCH=NO CODE_SIGNING_ALLOWED=NO \
    CONFIGURATION_BUILD_DIR="$work/simulator" OBJROOT="$work/obj-simulator" build
sim="$work/simulator/HaitNet.app"
codesign --force --sign - --timestamp=none "$sim"
identifier=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$sim/Info.plist")
xcrun simctl install "$udid" "$sim"
launch=$(xcrun simctl launch "$udid" "$identifier" -AppleLanguages '(zh-Hans)' -AppleLocale zh_CN)
echo "$launch"
sleep 5
kill -0 "$(echo "$launch" | awk '{print $NF}')"
xcrun simctl io "$udid" screenshot "$work/smoke/HaitNet-iPhone.png"
xcrun simctl terminate "$udid" "$identifier"
xcrun simctl shutdown "$udid"
echo "iOS app launched on the simulator."
