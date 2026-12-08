#!/usr/bin/env bash
set -euo pipefail
dir="$(cd "$(dirname "$0")" && pwd)"
out="$(mktemp -d)"
trap 'rm -rf -- "$out"' EXIT
jdk="${JAVA_HOME:-$HOME/tools/jdk-17}"
src="$dir/../src/com/futuresbasis/widget"
"$jdk/bin/javac" --release 8 -encoding UTF-8 -Xlint:all -Werror -d "$out" \
    "$src"/{MiniJson,Models,BasisEngine,WidgetSnapshotStore}.java "$dir/AndroidCoreTest.java"
"$jdk/bin/java" -cp "$out" com.futuresbasis.widget.AndroidCoreTest "$out"
