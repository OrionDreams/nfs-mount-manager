#!/bin/sh
# Run this script after ./publish.sh

ROOT="$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd)"
OUT="$ROOT/artifacts/local/linux-x64"

NFSMOUNTMANAGER_HELPER_PATH="$OUT/helper/nfsmountmanager-helper" \
  "$OUT/app/nfsmountmanager"