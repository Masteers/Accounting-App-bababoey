#!/usr/bin/env bash
# Pornește PostgreSQL de dezvoltare în Docker (container ce-postgres, port local 5433)
# și scrie config/appsettings.Development.json (ignorat de git). Serverul PostgreSQL local nu este atins.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
CFG="$ROOT/config/appsettings.Development.json"
NAME=ce-postgres
PORT=${CE_DB_PORT:-5433}

if [[ -f "$CFG" ]]; then
  PASS=$(python3 -c "import json,sys,re;cs=json.load(open(sys.argv[1]))['ConnectionStrings']['Main'];print(re.search(r'Password=([^;]+)',cs).group(1))" "$CFG")
else
  PASS=$(head -c 18 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | head -c 20)
fi

if docker ps -a --format '{{.Names}}' | grep -qx "$NAME"; then
  docker start "$NAME" >/dev/null
else
  docker run -d --name "$NAME" --restart unless-stopped \
    -e POSTGRES_USER=ce -e POSTGRES_PASSWORD="$PASS" -e POSTGRES_DB=contabilitate \
    -p 127.0.0.1:"$PORT":5432 -v ce-pgdata:/var/lib/postgresql/data postgres:17-alpine >/dev/null
fi

cat > "$CFG" <<JSON
{
  "ConnectionStrings": {
    "Main": "Host=127.0.0.1;Port=$PORT;Database=contabilitate;Username=ce;Password=$PASS"
  }
}
JSON
chmod 600 "$CFG"
for i in $(seq 1 30); do
  docker exec "$NAME" pg_isready -U ce -d contabilitate >/dev/null 2>&1 && { echo "PostgreSQL pornit pe 127.0.0.1:$PORT; configurare: $CFG"; exit 0; }
  sleep 1
done
echo "PostgreSQL nu a răspuns în 30 s" >&2; exit 1
