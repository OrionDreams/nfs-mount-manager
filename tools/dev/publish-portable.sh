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
  -p:PublishSingleFile=false \
  -p:PublishTrimmed=false \
  -p:PublishAot=false \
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

NFS_MOUNT_MANAGER_HELPER_PATH="\$DIR/helper/nfs-mount-manager-helper" \\
  "\$DIR/app/nfs-mount-manager"
EOF

chmod +x "$OUT/run.sh"

printf '\nPortable build complete:\n%s\n\n' "$OUT"
