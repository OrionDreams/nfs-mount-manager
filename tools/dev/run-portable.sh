#!/bin/sh
# Run this script after ./publish.sh

ROOT="$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd)"
OUT="$ROOT/artifacts/portable/linux-x64"

NFS_MOUNT_MANAGER_HELPER_PATH="$OUT/helper/nfs-mount-manager-helper" \
  "$OUT/app/nfs-mount-manager"
