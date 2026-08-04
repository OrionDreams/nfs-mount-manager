#!/bin/sh
dotnet publish src/NFSMountManager.App \
  -c Release \
  -r linux-x64 \
  --self-contained false \
  -p:PublishSingleFile=true \
  -o ./publish/app