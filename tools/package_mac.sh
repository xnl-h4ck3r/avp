#!/usr/bin/env bash
# Package the Mac port as AVP.app bundles, zipped per architecture.
#   tools/package_mac.sh        -> AVP-mac-arm64.zip (Apple Silicon)
#                                  AVP-mac-x64.zip   (Intel)
# Run from anywhere; uses the dotnet on PATH or ~/.dotnet/dotnet.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DOTNET="${DOTNET:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"

for RID in osx-arm64 osx-x64; do
  ARCH="${RID#osx-}"
  OUT="$ROOT/dist-mac/$RID"
  APP="$ROOT/dist-mac/$ARCH/AVP.app"
  echo "== $RID =="

  "$DOTNET" publish "$ROOT/AVP.Mac/AVP.Mac.csproj" -c Release -r "$RID" \
      --self-contained true -p:PublishSingleFile=true -o "$OUT" >/dev/null

  rm -rf "$APP"
  mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"

  # binary + content go side by side: AppContext.BaseDirectory is the
  # binary's directory, so assets/ resolves exactly like the dev build
  cp "$OUT/AVP" "$APP/Contents/MacOS/AVP"
  # the native libraries are not part of the single file; without them
  # the app cannot start
  for LIB in libSkiaSharp libHarfBuzzSharp libAvaloniaNative; do
    cp "$OUT/$LIB.dylib" "$APP/Contents/MacOS/"
  done
  cp -r "$OUT/assets" "$APP/Contents/MacOS/assets"
  rm -f "$APP/Contents/MacOS/assets/avp.ico"
  cp "$ROOT/assets/AVP.icns" "$APP/Contents/Resources/AVP.icns"
  chmod +x "$APP/Contents/MacOS/AVP"

  cat > "$APP/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN"
  "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key>            <string>AVP</string>
    <key>CFBundleDisplayName</key>     <string>AVP</string>
    <key>CFBundleIdentifier</key>      <string>local.avp.pomodoro</string>
    <key>CFBundleVersion</key>         <string>2.0.0</string>
    <key>CFBundleShortVersionString</key> <string>2.0.0</string>
    <key>CFBundlePackageType</key>     <string>APPL</string>
    <key>CFBundleExecutable</key>      <string>AVP</string>
    <key>CFBundleIconFile</key>        <string>AVP.icns</string>
    <key>LSMinimumSystemVersion</key>  <string>11.0</string>
    <key>LSUIElement</key>             <true/>
    <key>NSHighResolutionCapable</key> <true/>
</dict>
</plist>
PLIST

  cat > "$ROOT/dist-mac/$ARCH/READ ME FIRST.txt" <<'NOTE'
AVP is not signed with an Apple Developer ID, so macOS will refuse to
open it at first ("Apple could not verify AVP.app is free of malware").
The app is fine - this is just the missing signature.

To open it, do ONE of these:

1) Open Terminal and run (drag AVP.app onto the window to fill the path):

   xattr -rd com.apple.quarantine /path/to/AVP.app

2) Or: try to open the app once, then go to
   System Settings > Privacy & Security, scroll down to
   "AVP.app was blocked...", and click "Open Anyway".

AVP then lives in the menu bar (AVP icon) - there is no Dock icon.
NOTE

  ( cd "$ROOT/dist-mac/$ARCH" && rm -f "$ROOT/AVP-mac-$ARCH.zip" \
      && python3 -c "
import shutil, sys
shutil.make_archive(sys.argv[1], 'zip', '.')
" "$ROOT/AVP-mac-$ARCH" )
  echo "-> AVP-mac-$ARCH.zip"
done

echo
echo "Done. Note: the bundles are unsigned; on first run macOS users must"
echo "right-click AVP.app -> Open (or: xattr -rd com.apple.quarantine AVP.app)."
