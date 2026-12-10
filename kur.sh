#!/bin/bash
# ClaudeKota'yı derler, ~/Applications/ClaudeKota.app olarak kurar ve açar.
set -e
cd "$(dirname "$0")"

APP="$HOME/Applications/ClaudeKota.app"
mkdir -p "$APP/Contents/MacOS"

echo "Derleniyor…"
swiftc -O ClaudeKota.swift -o "$APP/Contents/MacOS/ClaudeKota"

cat > "$APP/Contents/Info.plist" <<'EOF'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleExecutable</key><string>ClaudeKota</string>
  <key>CFBundleIdentifier</key><string>local.claudekota</string>
  <key>CFBundleName</key><string>ClaudeKota</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>LSUIElement</key><true/>
</dict>
</plist>
EOF

codesign --force -s - "$APP" >/dev/null 2>&1 || true
pkill -x ClaudeKota 2>/dev/null || true
open "$APP"
echo "Kuruldu: $APP"
