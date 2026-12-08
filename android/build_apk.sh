#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"

JAVA_HOME="${JAVA_HOME:-$HOME/tools/jdk-17}"
ANDROID_SDK="${ANDROID_HOME:-$HOME/tools/android-sdk}"
BUILD_TOOLS="$ANDROID_SDK/build-tools/34.0.0"
PLATFORM_JAR="$ANDROID_SDK/platforms/android-34/android.jar"
KEYSTORE="${ANDROID_KEYSTORE:-$HOME/.android/futures-basis-widget.jks}"
KEY_ALIAS="${ANDROID_KEY_ALIAS:-basiswidget}"
: "${ANDROID_KEY_PASS:?Set ANDROID_KEY_PASS to the signing keystore password}"
export ANDROID_KEY_PASS

export JAVA_HOME
export PATH="$JAVA_HOME/bin:$PATH"

for req in "$JAVA_HOME/bin/javac" "$BUILD_TOOLS/aapt2" "$BUILD_TOOLS/d8" "$BUILD_TOOLS/zipalign" "$BUILD_TOOLS/apksigner" "$PLATFORM_JAR"; do
  if [ ! -e "$req" ]; then
    echo "Missing required Android build tool: $req" >&2
    exit 1
  fi
done

if [ ! -f "$KEYSTORE" ]; then
  mkdir -p "$(dirname "$KEYSTORE")"
  (umask 077; keytool -genkeypair -v \
    -keystore "$KEYSTORE" \
    -storetype PKCS12 \
    -alias "$KEY_ALIAS" \
    -keyalg RSA \
    -keysize 2048 \
    -validity 10000 \
    -storepass:env ANDROID_KEY_PASS \
    -keypass:env ANDROID_KEY_PASS \
    -dname "CN=FuturesBasisWidget, OU=Mobile, O=FuturesBasis, L=Shanghai, ST=Shanghai, C=CN")
  chmod 600 "$KEYSTORE"
fi

BUILD_DIR="$(mktemp -d "${TMPDIR:-/tmp}/futures-basis-apk.XXXXXXXX")"
trap 'rm -rf -- "$BUILD_DIR"' EXIT
GEN_DIR="$BUILD_DIR/gen"
OBJ_DIR="$BUILD_DIR/obj"
RES_OUT="$BUILD_DIR/res.zip"
UNSIGNED_APK="$BUILD_DIR/unsigned.apk"
ALIGNED_APK="$BUILD_DIR/aligned.apk"
DIST_DIR="${ANDROID_DIST_DIR:-$REPO_ROOT/dist}"
OUT_APK="$BUILD_DIR/贴水看板.apk"

mkdir -p "$GEN_DIR" "$OBJ_DIR" "$DIST_DIR"

# 1. Compile Android resources
"$BUILD_TOOLS/aapt2" compile --dir "$SCRIPT_DIR/res" -o "$RES_OUT"

# 2. Link resources & generate R.java + base APK
"$BUILD_TOOLS/aapt2" link \
  -o "$UNSIGNED_APK" \
  -I "$PLATFORM_JAR" \
  --manifest "$SCRIPT_DIR/AndroidManifest.xml" \
  --java "$GEN_DIR" \
  --min-sdk-version 24 \
  --target-sdk-version 34 \
  "$RES_OUT"

# 3. Compile Java sources (target Java 8 bytecode for API 24+ compatibility, zero warnings)
mapfile -t JAVA_FILES < <(find "$SCRIPT_DIR/src" "$GEN_DIR" -name "*.java" | sort)
javac \
  -encoding UTF-8 \
  --release 8 \
  -Xlint:all -Xlint:-options -Werror \
  -classpath "$PLATFORM_JAR" \
  -d "$OBJ_DIR" \
  "${JAVA_FILES[@]}"

# 4. Convert class files to classes.dex via d8
mapfile -t CLASS_FILES < <(find "$OBJ_DIR" -name "*.class" | sort)
"$BUILD_TOOLS/d8" \
  --release \
  --min-api 24 \
  --lib "$PLATFORM_JAR" \
  --output "$BUILD_DIR" \
  "${CLASS_FILES[@]}"

# 5. Add classes.dex to APK (using python zipfile for zero external zip dependency)
python3 - "$UNSIGNED_APK" "$BUILD_DIR/classes.dex" <<'PY'
import sys, zipfile
apk_path, dex_path = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(apk_path, "a", compression=zipfile.ZIP_DEFLATED) as zf:
    zf.write(dex_path, "classes.dex")
PY

# 6. Align APK on 4-byte boundaries
"$BUILD_TOOLS/zipalign" -f -p 4 "$UNSIGNED_APK" "$ALIGNED_APK"

# 7. Sign APK with v1 + v2 + v3 schemes
"$BUILD_TOOLS/apksigner" sign \
  --ks "$KEYSTORE" \
  --ks-key-alias "$KEY_ALIAS" \
  --ks-pass env:ANDROID_KEY_PASS \
  --key-pass env:ANDROID_KEY_PASS \
  --v1-signing-enabled true \
  --v2-signing-enabled true \
  --v3-signing-enabled true \
  --out "$OUT_APK" \
  "$ALIGNED_APK"

# 8. Verify alignment & signature
"$BUILD_TOOLS/zipalign" -c -p 4 "$OUT_APK"
"$BUILD_TOOLS/apksigner" verify --verbose "$OUT_APK"

mv -f "$OUT_APK" "$DIST_DIR/贴水看板.apk"
if [ -f "$OUT_APK.idsig" ]; then mv -f "$OUT_APK.idsig" "$DIST_DIR/贴水看板.apk.idsig"; fi
OUT_APK="$DIST_DIR/贴水看板.apk"
SIZE_BYTES=$(stat -c%s "$OUT_APK")
SIZE_KB=$(( (SIZE_BYTES + 1023) / 1024 ))
echo "APK_BUILD_OK: $OUT_APK (${SIZE_KB} KB / ${SIZE_BYTES} bytes)"
