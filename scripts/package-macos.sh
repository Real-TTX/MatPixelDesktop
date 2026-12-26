#!/bin/sh
# Packs a published MatPixel into MatPixel.app, a disk image and a ZIP.
#   scripts/package-macos.sh <publish folder> <osx-arm64|osx-x64> <version> <build number> <output folder>
set -eu
publish="$1"; rid="$2"; version="$3"; build="$4"; out="$5"
root="$(cd "$(dirname "$0")/.." && pwd)"
id="info.schmoldt.matpixel.desktop"
number="$(sed -n 's:.*<MatPixelMajor>\(.*\)</MatPixelMajor>.*:\1:p' "$root/Directory.Build.props").$(sed -n 's:.*<MatPixelMinor>\(.*\)</MatPixelMinor>.*:\1:p' "$root/Directory.Build.props").$build"
work="$(mktemp -d "${TMPDIR:-/tmp}/matpixel.XXXXXX")"; disk=""
# A volume of ours never stays behind, whatever fails.
clean() { [ -z "$disk" ] || hdiutil detach -force "$disk" > /dev/null 2>&1 || true; rm -rf "$work"; }
trap clean EXIT; trap 'exit 1' INT TERM
app="$work/image/MatPixel.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$work/MatPixel.iconset" "$out"
cp -R "$publish/." "$app/Contents/MacOS/"
# The assembly is called like the repository; what people see is MatPixel.
mv "$app/Contents/MacOS/MatPixelDesktop" "$app/Contents/MacOS/MatPixel"
chmod +x "$app/Contents/MacOS/MatPixel"

for size in 16 32 128 256 512; do
  sips -z $size $size "$root/branding/matpixel-mac-1024.png" --out "$work/MatPixel.iconset/icon_${size}x${size}.png" > /dev/null
  sips -z $((size * 2)) $((size * 2)) "$root/branding/matpixel-mac-1024.png" --out "$work/MatPixel.iconset/icon_${size}x${size}@2x.png" > /dev/null
done
iconutil -c icns "$work/MatPixel.iconset" -o "$app/Contents/Resources/MatPixel.icns"

cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleIdentifier</key><string>$id</string>
  <key>CFBundleName</key><string>MatPixel</string>
  <key>CFBundleDisplayName</key><string>MatPixel</string>
  <key>CFBundleExecutable</key><string>MatPixel</string>
  <key>CFBundleIconFile</key><string>MatPixel</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$number</string>
  <key>CFBundleVersion</key><string>$build</string>
  <key>CFBundleGetInfoString</key><string>MatPixel $version</string>
  <key>NSHumanReadableCopyright</key><string>© Matthias Schmoldt</string>
  <key>LSMinimumSystemVersion</key><string>13.0</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.graphics-design</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>CFBundleDevelopmentRegion</key><string>de</string>
  <key>CFBundleLocalizations</key><array><string>de</string><string>en</string></array>
$(for place in DesktopFolder DocumentsFolder DownloadsFolder RemovableVolumes NetworkVolumes; do echo "  <key>NS${place}UsageDescription</key><string>MatPixel öffnet und speichert hier deine Bilder.</string>"; done)
  <key>UTExportedTypeDeclarations</key>
  <array>
    <dict>
      <key>UTTypeIdentifier</key><string>info.schmoldt.matpixel.document</string>
      <key>UTTypeDescription</key><string>MatPixel-Bild</string>
      <key>UTTypeConformsTo</key><array><string>public.data</string><string>public.content</string></array>
      <key>UTTypeTagSpecification</key><dict><key>public.filename-extension</key><array><string>matpixel</string></array></dict>
    </dict>
  </array>
  <key>UTImportedTypeDeclarations</key>
  <array>
    <dict>
      <key>UTTypeIdentifier</key><string>org.openraster.image</string>
      <key>UTTypeDescription</key><string>OpenRaster</string>
      <key>UTTypeConformsTo</key><array><string>public.data</string><string>public.content</string></array>
      <key>UTTypeTagSpecification</key><dict><key>public.filename-extension</key><array><string>ora</string></array><key>public.mime-type</key><string>image/openraster</string></dict>
    </dict>
  </array>
  <key>CFBundleDocumentTypes</key>
  <array>
    <dict>
      <key>CFBundleTypeName</key><string>MatPixel-Bild</string>
      <key>CFBundleTypeRole</key><string>Editor</string>
      <key>LSHandlerRank</key><string>Owner</string>
      <key>LSItemContentTypes</key><array><string>info.schmoldt.matpixel.document</string></array>
    </dict>
    <dict>
      <key>CFBundleTypeName</key><string>Bild</string>
      <key>CFBundleTypeRole</key><string>Editor</string>
      <!-- Under "Open with", never in the place of the program that opens them now. -->
      <key>LSHandlerRank</key><string>Alternate</string>
      <key>LSItemContentTypes</key>
      <array>
$(for type in public.png public.jpeg org.webmproject.webp com.compuserve.gif com.microsoft.bmp public.avif public.tiff public.heic public.heif com.adobe.photoshop-image org.openraster.image; do echo "        <string>$type</string>"; done)
      </array>
    </dict>
  </array>
  <key>NSAppTransportSecurity</key><dict><key>NSAllowsLocalNetworking</key><true/></dict>
</dict>
</plist>
PLIST
plutil -lint "$app/Contents/Info.plist"
# With both languages macOS shows its dialogs in the one of the person.
mkdir -p "$app/Contents/Resources/de.lproj" "$app/Contents/Resources/en.lproj"
{ echo '"MatPixel-Bild" = "MatPixel picture"; "Bild" = "Picture";'
  for place in DesktopFolder DocumentsFolder DownloadsFolder RemovableVolumes NetworkVolumes; do echo "\"NS${place}UsageDescription\" = \"MatPixel opens and saves your pictures here.\";"; done; } > "$app/Contents/Resources/en.lproj/InfoPlist.strings"
echo '"CFBundleName" = "MatPixel";' > "$app/Contents/Resources/de.lproj/InfoPlist.strings"

# Every .NET program has the same UUID, and macOS remembers its question about the local network by it.
perl "$root/scripts/macho-uuid.pl" "$app/Contents/MacOS/MatPixel" "$id/$rid"
# Without a certificate of Apple: the first start needs a right click and "Open".
codesign --force --deep --sign - "$app"
codesign --verify --deep --strict "$app"
ln -s /Applications "$work/image/Programme"
# By hand and not with "create -srcfolder": that one ejects its volume only when everybody agrees, and simulators that hang refuse it for hours ("Ressource ist belegt"). Ours holds nothing but the copy,
# so it may be ejected by force. "makehybrid" needs no volume, but it loses the extended attributes, and in them are the signatures of the .NET libraries.
hdiutil create -size $(($(du -sm "$work/image" | cut -f1) + 40))m -fs HFS+ -volname MatPixel "$work/raw.dmg" > /dev/null
# At a place of its own: another MatPixel may be open, and macOS does not let everybody mount below /Volumes/Data.
attached="$(hdiutil attach -nobrowse -noautoopen -mountrandom /private/tmp "$work/raw.dmg")"
disk="$(echo "$attached" | sed -n 's:^\(/dev/disk[0-9]*\).*:\1:p' | head -1)"
volume="$(echo "$attached" | sed -n 's:.*\(/private/tmp/dmg\..*\):\1:p')"
[ -n "$disk" ]
[ -d "$volume" ]
ditto "$work/image" "$volume"
codesign --verify --deep --strict "$volume/MatPixel.app"
sync
hdiutil detach "$disk" > /dev/null 2>&1 || hdiutil detach -force "$disk" > /dev/null
disk=""
hdiutil convert "$work/raw.dmg" -ov -format UDZO -o "$out/MatPixel-macOS-${rid#osx-}.dmg" > /dev/null
cp -R "$app" "$out/"
# For the updates in the app and for MatLauncher.
ditto -c -k --keepParent "$app" "$out/MatPixel-macOS-${rid#osx-}.zip"
ls -l "$out"
