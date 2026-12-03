#!/usr/bin/env bash
set -euo pipefail

PROJECT_DIR="$(cd "$(dirname "$0")" && pwd)"
APP_NAME="KeySight"
APP_BUNDLE="/Applications/${APP_NAME}.app"
CLI_DEST="$HOME/.local/bin/keysight"

# Code signing.
#   KEYSIGHT_SIGN_IDENTITY  "Developer ID Application: <name> (<team id>)" from
#                           `security find-identity -v -p codesigning`. A stable identity keeps the
#                           Accessibility grant across rebuilds. Unset: ad-hoc signature (local use only;
#                           every rebuild changes it, so macOS asks for Accessibility again).
#   KEYSIGHT_NOTARY_PROFILE notarytool keychain profile (`xcrun notarytool store-credentials`). When set,
#                           the signed app is notarized and stapled. Needs KEYSIGHT_SIGN_IDENTITY.
SIGN_IDENTITY="${KEYSIGHT_SIGN_IDENTITY:--}"
NOTARY_PROFILE="${KEYSIGHT_NOTARY_PROFILE:-}"
if [[ -n "$NOTARY_PROFILE" && "$SIGN_IDENTITY" == "-" ]]; then
  echo "error: KEYSIGHT_NOTARY_PROFILE needs KEYSIGHT_SIGN_IDENTITY (notarization rejects ad-hoc signatures)" >&2
  exit 1
fi

# Hardened runtime (--options runtime) makes dyld ignore DYLD_* variables, so no library can be injected
# into the process that holds KeySight's Accessibility grant. No entitlements are added; in particular
# never com.apple.security.cs.allow-dyld-environment-variables or com.apple.security.cs.disable-library-validation.
SIGN_ARGS=(--force --options runtime --sign "$SIGN_IDENTITY")
if [[ "$SIGN_IDENTITY" != "-" ]]; then
  SIGN_ARGS+=(--timestamp)
fi

echo "==> Building ${APP_NAME} (arm64 release)..."
cd "$PROJECT_DIR"
BUILD_OUT="${PROJECT_DIR}/.build/release-direct"
mkdir -p "$BUILD_OUT"

SDK_PATH="$(xcrun --show-sdk-path)"
APP_BIN="${BUILD_OUT}/KeySightApp"
CLI_BIN="${BUILD_OUT}/keysight-cli"

# NUL-separated into an array, so a checkout path with spaces stays one argument per file (bash 3.2 has no mapfile).
APP_SOURCES=()
while IFS= read -r -d '' src; do
  APP_SOURCES+=("$src")
done < <(find "${PROJECT_DIR}/Sources/KeySight" -name '*.swift' -print0 | sort -z)
if [[ ${#APP_SOURCES[@]} -eq 0 ]]; then
  echo "error: no Swift sources found under ${PROJECT_DIR}/Sources/KeySight" >&2
  exit 1
fi

swiftc -O -whole-module-optimization \
  -target arm64-apple-macosx14.0 \
  -sdk "$SDK_PATH" \
  -framework AppKit -framework SwiftUI -framework ApplicationServices \
  -framework Carbon -framework CoreGraphics -framework IOKit -framework ServiceManagement \
  "${APP_SOURCES[@]}" \
  -o "$APP_BIN"

swiftc -O -whole-module-optimization \
  -target arm64-apple-macosx14.0 \
  -sdk "$SDK_PATH" \
  -framework AppKit -framework Foundation \
  "${PROJECT_DIR}/Sources/KeySightCLI/main.swift" \
  -o "$CLI_BIN"

echo "==> Generating native AppIcon.icns..."
ICON_TMP="$(mktemp -d)"
ICONSET="${ICON_TMP}/AppIcon.iconset"
mkdir -p "$ICONSET"

swift - "$ICONSET" <<'SWIFT'
import AppKit
import Foundation

let iconsetPath = CommandLine.arguments[1]
let sizes: [(Int, String)] = [
    (16, "icon_16x16.png"), (32, "icon_16x16@2x.png"),
    (32, "icon_32x32.png"), (64, "icon_32x32@2x.png"),
    (128, "icon_128x128.png"), (256, "icon_128x128@2x.png"),
    (256, "icon_256x256.png"), (512, "icon_256x256@2x.png"),
    (512, "icon_512x512.png"), (1024, "icon_512x512@2x.png")
]

for (px, filename) in sizes {
    let rep = NSBitmapImageRep(
        bitmapDataPlanes: nil, pixelsWide: px, pixelsHigh: px,
        bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
        colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0
    )!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)

    let size = CGFloat(px)
    let rect = CGRect(x: 0, y: 0, width: size, height: size)
    let inset = size * 0.08
    let card = rect.insetBy(dx: inset, dy: inset)
    let radius = size * 0.22

    // Obsidian gradient squircle
    let path = NSBezierPath(roundedRect: card, xRadius: radius, yRadius: radius)
    let grad = NSGradient(
        starting: NSColor(red: 0.09, green: 0.11, blue: 0.18, alpha: 1.0),
        ending: NSColor(red: 0.04, green: 0.05, blue: 0.09, alpha: 1.0)
    )!
    grad.draw(in: path, angle: -90)

    // Mint/Cyan rim stroke
    NSColor(red: 0.35, green: 0.95, blue: 0.78, alpha: 0.65).setStroke()
    path.lineWidth = max(1.0, size * 0.025)
    path.stroke()

    // Inner tactile keycap
    let inner = card.insetBy(dx: size * 0.14, dy: size * 0.14)
    let innerPath = NSBezierPath(roundedRect: inner, xRadius: size * 0.12, yRadius: size * 0.12)
    let innerGrad = NSGradient(
        starting: NSColor(red: 0.20, green: 0.25, blue: 0.36, alpha: 0.95),
        ending: NSColor(red: 0.11, green: 0.14, blue: 0.22, alpha: 0.95)
    )!
    innerGrad.draw(in: innerPath, angle: -90)
    NSColor.white.withAlphaComponent(0.28).setStroke()
    innerPath.lineWidth = max(0.8, size * 0.015)
    innerPath.stroke()

    // Glowing ⌘ glyph
    let font = NSFont.systemFont(ofSize: size * 0.36, weight: .bold)
    let attrs: [NSAttributedString.Key: Any] = [
        .font: font,
        .foregroundColor: NSColor(red: 0.35, green: 0.95, blue: 0.78, alpha: 1.0)
    ]
    let glyph = NSAttributedString(string: "⌘", attributes: attrs)
    let gSize = glyph.size()
    glyph.draw(at: NSPoint(x: (size - gSize.width) / 2, y: (size - gSize.height) / 2 - size * 0.01))

    NSGraphicsContext.restoreGraphicsState()
    let data = rep.representation(using: .png, properties: [:])!
    try data.write(to: URL(fileURLWithPath: "\(iconsetPath)/\(filename)"))
}
SWIFT

iconutil -c icns "$ICONSET" -o "${ICON_TMP}/AppIcon.icns"

echo "==> Packaging ${APP_BUNDLE}..."
# Gracefully terminate any running instance before replacing bundle
pkill -x "${APP_NAME}" 2>/dev/null || true
sleep 0.2

rm -rf "$APP_BUNDLE"
mkdir -p "${APP_BUNDLE}/Contents/MacOS" "${APP_BUNDLE}/Contents/Resources"
cp "$APP_BIN" "${APP_BUNDLE}/Contents/MacOS/${APP_NAME}"
cp "${PROJECT_DIR}/Info.plist" "${APP_BUNDLE}/Contents/Info.plist"
cp "${ICON_TMP}/AppIcon.icns" "${APP_BUNDLE}/Contents/Resources/AppIcon.icns"
rm -rf "$ICON_TMP"

if [[ "$SIGN_IDENTITY" == "-" ]]; then
  echo "==> Ad-hoc code signing ${APP_BUNDLE} (hardened runtime; set KEYSIGHT_SIGN_IDENTITY for a stable signature)..."
else
  echo "==> Code signing ${APP_BUNDLE} with ${SIGN_IDENTITY} (hardened runtime)..."
fi
# Sign nested code (each framework, helper or login item) explicitly before the bundle, instead of --deep
# (which signs whatever it finds with the outer options). The bundle currently has no nested code; the main executable is signed with the bundle.
for nested in "${APP_BUNDLE}/Contents/Frameworks" "${APP_BUNDLE}/Contents/Helpers" "${APP_BUNDLE}/Contents/Library/LoginItems"; do
  [[ -d "$nested" ]] || continue
  while IFS= read -r -d '' item; do
    codesign "${SIGN_ARGS[@]}" "$item"
  done < <(find "$nested" -mindepth 1 -maxdepth 1 -print0 | sort -z)
done
codesign "${SIGN_ARGS[@]}" "$APP_BUNDLE"
codesign --verify --strict --verbose=2 "$APP_BUNDLE"

SIG_INFO="$(codesign -dv --verbose=2 "$APP_BUNDLE" 2>&1)"
RUNTIME_RE='flags=0x[0-9a-f]+\([^)]*runtime'
if [[ ! "$SIG_INFO" =~ $RUNTIME_RE ]]; then
  echo "error: ${APP_BUNDLE} is not signed with the hardened runtime" >&2
  exit 1
fi
ENTITLEMENTS="$(codesign -d --entitlements - "$APP_BUNDLE" 2>/dev/null || true)"
if [[ "$ENTITLEMENTS" == *allow-dyld-environment-variables* || "$ENTITLEMENTS" == *disable-library-validation* ]]; then
  echo "error: ${APP_BUNDLE} carries an entitlement that re-enables library injection" >&2
  exit 1
fi

if [[ -n "$NOTARY_PROFILE" ]]; then
  echo "==> Notarizing ${APP_BUNDLE} (profile ${NOTARY_PROFILE})..."
  NOTARY_TMP="$(mktemp -d)"
  ditto -c -k --keepParent "$APP_BUNDLE" "${NOTARY_TMP}/${APP_NAME}.zip"
  xcrun notarytool submit "${NOTARY_TMP}/${APP_NAME}.zip" --keychain-profile "$NOTARY_PROFILE" --wait
  xcrun stapler staple "$APP_BUNDLE"
  rm -rf "$NOTARY_TMP"
fi

echo "==> Installing CLI companion to ${CLI_DEST}..."
codesign "${SIGN_ARGS[@]}" --identifier us.thisness.keysight.cli "$CLI_BIN"
mkdir -p "$(dirname "$CLI_DEST")"
cp "$CLI_BIN" "$CLI_DEST"
chmod +x "$CLI_DEST"

echo "==> Built & installed:"
echo "    App: ${APP_BUNDLE}"
echo "    CLI: ${CLI_DEST}"
if [[ "$SIGN_IDENTITY" == "-" ]]; then
  echo ""
  echo "NOTE: this build is ad-hoc signed. macOS ties the Accessibility grant to the signature, so after a rebuild"
  echo "      hold-peek, X-Ray and live menus stop working even though System Settings still shows KeySight enabled."
  echo "      Remove KeySight under System Settings > Privacy & Security > Accessibility and add it again, or set"
  echo "      KEYSIGHT_SIGN_IDENTITY to a code-signing identity so the grant survives rebuilds."
fi
