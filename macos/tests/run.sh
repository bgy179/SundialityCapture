#!/bin/bash
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
mkdir -p "$root/build"
swiftc -D TESTING -parse-as-library -target "$(uname -m)-apple-macosx13.0" \
    "$root/SundialityCapture.swift" "$root/DeepSeek.swift" "$root/WordReport.swift" \
    "$root/DocxPictureSwap.swift" "$root/ImageHash.swift" "$root/TemplateSwapView.swift" "$root/tests/Tests.swift" \
    -o "$root/build/tests"
"$root/build/tests"
