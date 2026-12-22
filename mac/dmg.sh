#!/bin/bash
# Makes mac/build/NotchBar-mac.dmg from the app that build.sh made. Opening it shows NotchBar
# next to the Applications folder, with an arrow saying to drag one onto the other.
# Uses create-dmg (brew install create-dmg) for the window layout, or a plain disk image without it.
set -euo pipefail
cd "$(dirname "$0")"

app="build/NotchBar.app"
out="build/NotchBar-mac.dmg"
[ -d "$app" ] || { echo "Run build.sh first."; exit 1; }
rm -f "$out"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
mkdir "$work/disk"
cp -R "$app" "$work/disk/"

# One picture for normal and Retina screens.
background="Resources/dmg-background.png"
if tiffutil -cathidpicheck Resources/dmg-background.png Resources/dmg-background@2x.png -out "$work/background.tiff" 2>/dev/null; then
    background="$work/background.tiff"
fi

made=no
if command -v create-dmg >/dev/null; then
    # Finder lays out the window. Try twice, because Finder is sometimes slow to answer on a fresh machine.
    for try in 1 2; do
        if create-dmg --volname "NotchBar" --volicon Resources/NotchBar.icns --background "$background" \
            --window-pos 200 120 --window-size 660 400 --icon-size 112 --text-size 13 \
            --icon "NotchBar.app" 170 200 --hide-extension "NotchBar.app" --app-drop-link 490 200 \
            "$out" "$work/disk"; then
            made=yes; break
        fi
        rm -f "$out"; sleep 5
    done
fi

if [ "$made" = no ]; then
    echo "Making a plain disk image instead."
    ln -s /Applications "$work/disk/Applications"
    hdiutil create -volname "NotchBar" -srcfolder "$work/disk" -ov -format UDZO "$out"
fi

hdiutil verify "$out"
echo "Built mac/$out"
