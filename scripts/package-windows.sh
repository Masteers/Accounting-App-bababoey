#!/usr/bin/env bash
# Pachetul Windows care merge fără alte instalări (D-082): ContabilitateEnterprise.exe + serverul PostgreSQL portabil în „pgsql”.
# La prima pornire programul creează singur baza locală în %LOCALAPPDATA%\Contabilitate_Enterprise\pgdata.
#
# Utilizare: scripts/package-windows.sh [arhiva-postgresql-windows.zip]
#   Fără argument se descarcă arhiva oficială EDB (PostgreSQL License — redistribuirea este permisă) și i se verifică SHA-256.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
PG_VERSION=17.12-1
PG_URL="https://get.enterprisedb.com/postgresql/postgresql-${PG_VERSION}-windows-x64-binaries.zip"
PG_SHA256=a2cd8a774389347b70be7748ac4a37ef43cb6ee539c5fc3e85ae264b15e4a04c

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
PG_ZIP="${1:-}"
if [ -z "$PG_ZIP" ]; then
  PG_ZIP="$WORK/pg.zip"
  curl -fsSL -o "$PG_ZIP" "$PG_URL"
fi
echo "$PG_SHA256  $PG_ZIP" | sha256sum -c -

OUT=dist/win-x64-complet
rm -rf "$OUT"
dotnet publish frontend/CE.Desktop -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "$OUT" -v q
cp docs/INSTALARE.md config/appsettings.example.json "$OUT/"

# doar serverul și uneltele lui (fără pgAdmin, StackBuilder, documentație, fișiere de compilare)
unzip -q "$PG_ZIP" 'pgsql/bin/*' 'pgsql/lib/*' 'pgsql/share/*' 'pgsql/server_license.txt' 'pgsql/commandlinetools_3rd_party_licenses.txt' \
  'pgsql/pgAdmin 4/python/vcruntime140.dll' 'pgsql/pgAdmin 4/python/vcruntime140_1.dll' -d "$WORK/x"
P="$WORK/x/pgsql"
mv "$P/pgAdmin 4/python/"vcruntime140*.dll "$P/bin/" && rm -rf "$P/pgAdmin 4"
rm -f "$P"/bin/stackbuilder.exe "$P"/bin/wx*.dll "$P"/bin/ecpg.exe "$P"/bin/libecpg*.dll "$P"/bin/libpgtypes.dll \
      "$P"/bin/*.lib "$P"/bin/test_cloexec.exe "$P"/bin/testplug.dll "$P"/lib/*.lib
mv "$P" "$OUT/pgsql"

(cd dist && rm -f ContabilitateEnterprise-windows-complet.zip && zip -qr -9 ContabilitateEnterprise-windows-complet.zip win-x64-complet)
ls -la "$OUT" dist/ContabilitateEnterprise-windows-complet.zip
sha256sum dist/ContabilitateEnterprise-windows-complet.zip
