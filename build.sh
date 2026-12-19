#!/bin/sh
# Build do APK em C# puro (.NET for Android), sem game engine.
# Requer .NET SDK 8 + workload android, JDK 17 e Android SDK 33.
set -e
cd "$(dirname "$0")"

# Sprites/backgrounds/icone/capa ficam em assets-src/*.b64 no repositorio.
if [ -d assets-src ]; then
  mkdir -p Assets Resources/drawable
  for f in assets-src/*.b64; do
    [ -e "$f" ] || continue
    base=$(basename "$f" .b64)
    case "$base" in
      assets__*) rel="Assets/${base#assets__}" ;;
      res__drawable__*) rel="Resources/drawable/${base#res__drawable__}" ;;
      *) rel="$base" ;;
    esac
    mkdir -p "$(dirname "$rel")"
    base64 -d "$f" > "$rel"
  done
fi

DOTNET="${DOTNET:-dotnet}"
"$DOTNET" publish Lumenfall.csproj -c Release -f net8.0-android33.0 \
  -p:AndroidPackageFormat=apk -p:AndroidSdkDirectory="${ANDROID_HOME:-$ANDROID_SDK_ROOT}"

mkdir -p build
APK=$(find bin/Release/net8.0-android33.0 -name '*-Signed.apk' | head -1)
if [ -z "$APK" ]; then APK=$(find bin/Release/net8.0-android33.0 -name '*.apk' | head -1); fi
cp "$APK" build/lumenfall.apk
ls -lh build/lumenfall.apk
echo "OK: build/lumenfall.apk"
