#!/bin/bash
# Builds NotchBar.app and NotchBar-mac.zip in mac/build. Needs macOS 14 and Xcode 16.3 or newer.
set -euo pipefail
cd "$(dirname "$0")"

version="${VERSION:-1.0}"
app="build/NotchBar.app"
rm -rf build
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"

# One program for Apple silicon and Intel.
for arch in arm64 x86_64; do
    swift build -c release --triple "$arch-apple-macosx14.0" --scratch-path ".build/$arch"
done
lipo -create -output "$app/Contents/MacOS/NotchBar" \
    "$(swift build -c release --triple arm64-apple-macosx14.0 --scratch-path .build/arm64 --show-bin-path)/NotchBar" \
    "$(swift build -c release --triple x86_64-apple-macosx14.0 --scratch-path .build/x86_64 --show-bin-path)/NotchBar"

cp Resources/Info.plist "$app/Contents/Info.plist"
cp Resources/NotchBar.icns "$app/Contents/Resources/"
/usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $version" "$app/Contents/Info.plist"

# "-" signs without an Apple account. With one, set SIGN to its identity.
codesign --force --sign "${SIGN:--}" "$app"
codesign --verify --strict "$app"
ditto -c -k --keepParent "$app" build/NotchBar-mac.zip
echo "Built mac/$app"
