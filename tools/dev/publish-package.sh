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
  "$STAGE/usr/lib/nfsmountmanager/app" \
  "$STAGE/usr/lib/nfsmountmanager/helper" \
  "$STAGE/usr/share/applications" \
  "$STAGE/usr/share/polkit-1/actions"

dotnet publish "$ROOT/src/NFSMountManager.App" \
  -c Release \
  -r linux-x64 \
  --self-contained false \
  -o "$PUBLISH/app"

dotnet publish "$ROOT/src/NFSMountManager.Helper" \
  -c Release \
  -r linux-x64 \
  --self-contained false \
  -o "$PUBLISH/helper"

cp -a "$PUBLISH/app/." \
  "$STAGE/usr/lib/nfsmountmanager/app/"

cp -a "$PUBLISH/helper/." \
  "$STAGE/usr/lib/nfsmountmanager/helper/"

ln -s ../lib/nfsmountmanager/app/nfsmountmanager \
  "$STAGE/usr/bin/nfsmountmanager"

cp "$ROOT/packaging/linux/io.github.nfsmountmanager.desktop" \
  "$STAGE/usr/share/applications/"

cp "$ROOT/packaging/linux/io.github.nfsmountmanager.policy" \
  "$STAGE/usr/share/polkit-1/actions/"

printf '\nPackage staging complete:\n%s\n\n' "$STAGE"