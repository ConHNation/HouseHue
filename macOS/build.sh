#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
app=build/HouseHue.app
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" build/HouseHue.iconset
for size in 16 32 128 256 512; do
  for scale in 1 2; do
    side=$((size*scale))
    suffix=""
    if [[ "$scale" == 2 ]]; then suffix="@2x"; fi
    sips -z "$side" "$side" ../Windows/D.png --out "build/HouseHue.iconset/icon_${size}x${size}${suffix}.png" >/dev/null
  done
done
iconutil -c icns build/HouseHue.iconset -o "$app/Contents/Resources/HouseHue.icns"
cp Info.plist "$app/Contents/"
cp ../LICENSE "$app/Contents/Resources/"
for arch in arm64 x86_64; do
  xcrun swiftc -swift-version 5 -target "$arch-apple-macos13.0" -parse-as-library -O -whole-module-optimization Core.swift HouseHue.swift -o "build/hue-$arch"
done
lipo -create build/hue-arm64 build/hue-x86_64 -output "$app/Contents/MacOS/HouseHue"
codesign --force -s - "$app"
codesign --verify --strict "$app"
lipo -verify_arch arm64 x86_64 "$app/Contents/MacOS/HouseHue"
"$app/Contents/MacOS/HouseHue" --test
ditto -c -k --keepParent "$app" build/HouseHue-macOS.zip
mkdir -p build/extracted
ditto -x -k build/HouseHue-macOS.zip build/extracted
codesign --verify --strict build/extracted/HouseHue.app
build/extracted/HouseHue.app/Contents/MacOS/HouseHue --ui-test
