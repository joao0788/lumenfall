#!/bin/sh
# Build do APK sem Gradle e sem game engine: javac + d8 + aapt + apksigner.
# Requer JDK 17 e Android SDK (platforms;android-33 e build-tools;33.0.2).
set -e
cd "$(dirname "$0")"

SDK="${ANDROID_HOME:-${ANDROID_SDK_ROOT:-/usr/lib/android-sdk}}"
JAR="$SDK/platforms/android-33/android.jar"
BT="$SDK/build-tools/33.0.2"
if [ ! -f "$JAR" ]; then JAR="$SDK/platforms/android-23/android.jar"; fi
if [ ! -x "$BT/aapt" ]; then BT=""; fi
AAPT="${BT:+$BT/}aapt"
D8="${BT:+$BT/}d8"
ZIPALIGN="${BT:+$BT/}zipalign"
APKSIGNER="${BT:+$BT/}apksigner"

# Os sprites/backgrounds ficam em assets-src/*.b64 no repositorio e sao
# decodificados aqui antes de empacotar o APK.
mkdir -p assets res/drawable
for f in assets-src/*.b64; do
  [ -e "$f" ] || continue
  base=$(basename "$f" .b64)
  rel=$(printf '%s' "$base" | sed 's/__/\//g')
  mkdir -p "$(dirname "$rel")"
  base64 -d "$f" > "$rel"
done

rm -rf build
mkdir -p build/classes
javac -nowarn -encoding utf-8 --release 8 -cp "$JAR" -d build/classes src/com/b13/lumenfall/*.java
"$D8" --min-api 26 --output build build/classes/com/b13/lumenfall/*.class
"$AAPT" package -f -M AndroidManifest.xml -S res -A assets -I "$JAR" -F build/raw.apk
(cd build && "$AAPT" add raw.apk classes.dex >/dev/null)
"$ZIPALIGN" -f 4 build/raw.apk build/aligned.apk
if [ ! -f debug.keystore ]; then
  keytool -genkeypair -keystore debug.keystore -storepass android -keypass android \
    -alias debug -keyalg RSA -keysize 2048 -validity 10000 -dname CN=Debug >/dev/null
fi
"$APKSIGNER" sign --ks debug.keystore --ks-pass pass:android --key-pass pass:android \
  --out build/lumenfall.apk build/aligned.apk
"$APKSIGNER" verify build/lumenfall.apk
ls -lh build/lumenfall.apk
echo "OK: build/lumenfall.apk"
