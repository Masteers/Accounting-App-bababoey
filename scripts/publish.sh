#!/usr/bin/env bash
# Construiește executabilele autonome (nu necesită .NET instalat) pentru Windows și Linux în dist/.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
rm -rf dist
for rid in win-x64 linux-x64; do
  dotnet publish frontend/CE.Desktop -c Release -r "$rid" --self-contained true \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "dist/$rid"
  cp docs/INSTALARE.md config/appsettings.example.json "dist/$rid/"
done
(cd dist && zip -qr ContabilitateEnterprise-win-x64.zip win-x64 && tar czf ContabilitateEnterprise-linux-x64.tar.gz linux-x64)
ls -la dist
