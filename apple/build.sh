#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
work="$PWD/build"
export_dir="$work/export"
mkdir -p "$export_dir"

build_app() {
    local sdk="$1" platform="$2" arch="$3"
    xcodebuild -quiet -project HaitNet.xcodeproj -target "HaitNet-$platform" \
        -configuration Release -sdk "$sdk" ARCHS="$arch" ONLY_ACTIVE_ARCH=NO \
        CODE_SIGNING_ALLOWED=NO CODE_SIGNING_REQUIRED=NO \
        CONFIGURATION_BUILD_DIR="$work/$sdk" OBJROOT="$work/obj-$sdk" build
}

build_app macosx macOS "arm64 x86_64"
mac="$work/macosx/HaitNet.app"
plutil -lint "$mac/Contents/Info.plist"
lipo "$mac/Contents/MacOS/HaitNet" -verify_arch arm64 x86_64
codesign --force --sign - --timestamp=none "$mac"
codesign --verify --strict --verbose=2 "$mac"
ditto -c -k --keepParent "$mac" "$export_dir/HaitNet-macOS-universal.zip"

build_app iphoneos iOS arm64
ios="$work/iphoneos/HaitNet.app"
plutil -lint "$ios/Info.plist"
lipo "$ios/HaitNet" -verify_arch arm64
stage="$(mktemp -d "$work/stage.XXXXXX")"
mkdir -p "$stage/Payload"
ditto "$ios" "$stage/Payload/HaitNet.app"
ditto -c -k --keepParent "$stage/Payload" "$export_dir/HaitNet-iOS-unsigned.ipa"
(cd "$export_dir" && shasum -a 256 HaitNet-* > SHA256SUMS.txt)
