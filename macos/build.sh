#!/bin/bash
set -euo pipefail

root="$(cd "$(dirname "$0")" && pwd)"
app="$root/build/Sundiality Capture.app"
mkdir -p "$app/Contents/MacOS"
cp "$root/Info.plist" "$app/Contents/Info.plist"
swiftc -parse-as-library -O -target "$(uname -m)-apple-macosx13.0" \
    "$root/SundialityCapture.swift" "$root/DeepSeek.swift" "$root/WordReport.swift" \
    "$root/DocxPictureSwap.swift" "$root/ImageHash.swift" "$root/TemplateSwapView.swift" \
    -o "$app/Contents/MacOS/SundialityCapture"
codesign --force --sign - "$app"
echo "Built: $app"
