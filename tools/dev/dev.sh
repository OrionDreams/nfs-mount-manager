#!/bin/sh

# Use this to build the app while coding

set -eu

ROOT="$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd)"
CONFIGURATION="${CONFIGURATION:-Debug}"

APP="$ROOT/src/NFSMountManager.App"
HELPER="$ROOT/src/NFSMountManager.Helper"

dotnet build "$ROOT/NFSMountManager.slnx" \
  -c "$CONFIGURATION"

HELPER_BIN="$HELPER/bin/$CONFIGURATION/net10.0/nfs-mount-manager-helper"

export NFS_MOUNT_MANAGER_HELPER_PATH="$HELPER_BIN"

exec dotnet run \
  --project "$APP" \
  -c "$CONFIGURATION" \
  --no-build
