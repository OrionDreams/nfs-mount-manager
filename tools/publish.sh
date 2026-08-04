#!/bin/sh

# Publishes the app at /artifacts/publish/NFSMountManager.App/release_linux-x64/
dotnet publish src/NFSMountManager.App \
  -c Release \
  -r linux-x64 \
  --self-contained false \
  --artifacts-path artifacts