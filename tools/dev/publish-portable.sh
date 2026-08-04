#!/bin/sh
set -eu

ROOT="$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd)"
OUT="$ROOT/artifacts/portable/linux-x64"

rm -rf "$OUT"
mkdir -p "$OUT/app" "$OUT/helper"

dotnet publish "$ROOT/src/NFSMountManager.App" \
  -c Release \
  -r linux-x64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:DebugType=none \
  -p:DebugSymbols=false \
  -o "$OUT/app"

dotnet publish "$ROOT/src/NFSMountManager.Helper" \
  -c Release \
  -r linux-x64 \
  -p:PublishAot=true \
  -p:DebugType=none \
  -p:DebugSymbols=false \
  -o "$OUT/helper"

cat > "$OUT/run.sh" <<EOF
#!/bin/sh
DIR="\$(CDPATH= cd -- "\$(dirname -- "\$0")" && pwd)"

NFSMOUNTMANAGER_HELPER_PATH="\$DIR/helper/nfsmountmanager-helper" \\
  "\$DIR/app/nfsmountmanager"
EOF

chmod +x "$OUT/run.sh"

printf '\nPortable build complete:\n%s\n\n' "$OUT"