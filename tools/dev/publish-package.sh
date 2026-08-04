#!/bin/sh
set -eu

ROOT="$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd)"

PUBLISH="$ROOT/artifacts/package/linux-x64/publish"
STAGE="$ROOT/artifacts/package/linux-x64/stage"

rm -rf "$PUBLISH" "$STAGE"

mkdir -p \
  "$PUBLISH/app" \
  "$PUBLISH/helper" \
  "$STAGE/usr/bin" \
  "$STAGE/usr/lib/nfs-mount-manager/app" \
  "$STAGE/usr/libexec" \
  "$STAGE/usr/share/applications" \
  "$STAGE/usr/share/polkit-1/actions"

dotnet publish "$ROOT/src/NFSMountManager.App" \
  -c Release \
  -r linux-x64 \
  --self-contained true \
  -p:PublishSingleFile=false \
  -p:PublishTrimmed=false \
  -p:PublishAot=false \
  -p:DebugType=none \
  -p:DebugSymbols=false \
  -o "$PUBLISH/app"

dotnet publish "$ROOT/src/NFSMountManager.Helper" \
  -c Release \
  -r linux-x64 \
  --self-contained true \
  -p:PublishAot=true \
  -p:DebugType=none \
  -p:DebugSymbols=false \
  -o "$PUBLISH/helper"

cp -a "$PUBLISH/app/." \
  "$STAGE/usr/lib/nfs-mount-manager/app/"

cp -a "$PUBLISH/helper/." \
  "$STAGE/usr/libexec/"

ln -s ../lib/nfs-mount-manager/app/nfs-mount-manager \
  "$STAGE/usr/bin/nfs-mount-manager"

cp "$ROOT/packaging/linux/io.github.oriondreams.NFSMountManager.desktop" \
  "$STAGE/usr/share/applications/"

cp "$ROOT/packaging/polkit/io.github.oriondreams.NFSMountManager.policy" \
  "$STAGE/usr/share/polkit-1/actions/"

printf '\nPackage staging complete:\n%s\n\n' "$STAGE"
