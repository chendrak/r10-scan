#!/bin/sh
# Builds the downloads. Each holds the window and the r10scan command, and needs nothing else installed.
#
#   ./package.sh                     both, into dist (needs a Mac)
#   ./package.sh mac                 only "R10 Scan.app" and R10-Scan-Mac.zip (needs a Mac)
#   ./package.sh windows             only R10-Scan-Windows.zip (on Windows: run it in Git Bash)
#   ./package.sh both dist-next      into another folder, for when the app in dist is open
set -e
cd "$(dirname "$0")"
what=${1:-both}
out=${2:-dist}
case "$what" in mac|windows|both) ;; *) echo "Say mac, windows or both."; exit 1 ;; esac
case "$out" in */*) echo "The folder can't have a slash in it."; exit 1 ;; dist|dist-*) ;; *) echo "The folder has to be called dist or dist-something."; exit 1 ;; esac
if [ "$(uname)" = Darwin ] && pgrep -f "$PWD/$out/R10 Scan.app/" >/dev/null; then echo "R10 Scan is open. Quit it first, or build into another folder."; exit 1; fi
rm -rf "$out"
mkdir "$out"

publish() { # system, folder
  for p in R10.Cli R10.App; do dotnet publish "src/$p" -c Release -r "$1" --self-contained -p:DebugType=none -o "$2" -v quiet --nologo; done
  # Some packages bring files that only help their own makers.
  find "$2" -type f \( -name '*.pdb' -o -name '*.lib' \) -delete
}

licenses() { # folder
  mkdir -p "$1/licenses"
  cp licenses/* "$1/licenses/"
  cp LICENSE "$1/licenses/R10-Scan.txt"
}

mac() {
  app="$out/R10 Scan.app"
  publish osx-arm64 "$app/Contents/MacOS"
  mkdir -p "$app/Contents/Resources"
  cp src/R10.App/Assets/icon.icns "$app/Contents/Resources/"
  licenses "$app/Contents/Resources"
  cat > "$app/Contents/Info.plist" <<'P'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>local.r10scan</string>
<key>CFBundleName</key><string>R10 Scan</string>
<key>CFBundleExecutable</key><string>R10 Scan</string>
<key>CFBundleIconFile</key><string>icon</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>2.0</string>
<key>CFBundleVersion</key><string>3</string>
<key>LSMinimumSystemVersion</key><string>14.0</string>
<key>NSHighResolutionCapable</key><true/>
<!-- A scan must not slow down when another window is in front. -->
<key>NSAppSleepDisabled</key><true/>
<key>NSRemovableVolumesUsageDescription</key><string>The scanner shows up as a USB drive. R10 Scan talks to it through that drive.</string>
<key>NSDesktopFolderUsageDescription</key><string>Scans are saved here.</string>
<key>NSDocumentsFolderUsageDescription</key><string>Scans are saved here.</string>
<key>NSDownloadsFolderUsageDescription</key><string>Scans are saved here.</string>
</dict></plist>
P
  # Everything next to the program counts as code to macOS, so each file gets a signature.
  # The program itself comes last, together with the whole app.
  find "$app/Contents/MacOS" -type f ! -name "R10 Scan" -exec codesign --force --sign - {} + 2>/dev/null
  codesign --force --sign - "$app"
  codesign --verify --strict "$app"
  ditto -c -k --keepParent "$app" "$out/R10-Scan-Mac.zip" # keeps the signatures, which plain zip may not
  echo "Built $app and $out/R10-Scan-Mac.zip"
}

windows() {
  publish win-x64 "$out/R10 Scan"
  licenses "$out/R10 Scan"
  # Git Bash has no zip, but GitHub's Windows computers and many others have 7z.
  (cd "$out" && if command -v zip >/dev/null; then zip -qr R10-Scan-Windows.zip "R10 Scan"; else 7z a -bso0 -bsp0 R10-Scan-Windows.zip "R10 Scan"; fi)
  rm -rf "$out/R10 Scan"
  echo "Built $out/R10-Scan-Windows.zip"
}

if [ "$what" != windows ]; then mac; fi
if [ "$what" != mac ]; then windows; fi
