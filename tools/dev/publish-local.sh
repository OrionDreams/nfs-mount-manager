#!/bin/sh

# Use this for locally running the real published app

set -eu

ROOT="$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd)"
OUT="$ROOT/artifacts/local/linux-x64"

rm -rf "$OUT"
mkdir -p "$OUT/app" "$OUT/helper"

dotnet publish "$ROOT/src/NFSMountManager.App" \
  -c Release \
  -r linux-x64 \
  --self-contained false \
  -o "$OUT/app"

dotnet publish "$ROOT/src/NFSMountManager.Helper" \
  -c Release \
  -r linux-x64 \
  --self-contained false \
  -o "$OUT/helper"

printf '\nLocal publish complete:\n%s\n\n' "$OUT"