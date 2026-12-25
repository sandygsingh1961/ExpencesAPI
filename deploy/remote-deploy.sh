#!/usr/bin/env bash
# Runs ON the instance as root (sudo). Usage: remote-deploy.sh <sha> <extracted-dir>
set -euo pipefail
SHA=$1; SRC=$2
APP=/opt/expences; DATA=/var/lib/expences; REL=$APP/releases/$SHA; PORT=8080   # nginx on the web tier proxies /api/ to <this instance>:8080

# Settings arrive on stdin as KEY=VALUE lines and are merged into /etc/expences/api.env (each key replaces its old line).
# Read them first, before anything else touches stdin.
SETTINGS=()
if [ ! -t 0 ]; then while IFS= read -r line || [ -n "$line" ]; do [ -n "$line" ] && SETTINGS+=("$line"); done; fi
mkdir -p /etc/expences
if [ ${#SETTINGS[@]} -gt 0 ]; then
  umask 077
  touch /etc/expences/api.env
  for line in "${SETTINGS[@]}"; do
    key=${line%%=*}
    { grep -v "^${key}=" /etc/expences/api.env || true; printf '%s\n' "$line"; } > /etc/expences/api.env.new
    mv /etc/expences/api.env.new /etc/expences/api.env
  done
  chmod 600 /etc/expences/api.env
fi

# The health check (and anyone testing on the box) calls the API as 127.0.0.1, so AllowedHosts must always include
# the local names. Without them the host filter answers 400 and the release is judged unhealthy.
if grep -q '^AllowedHosts=' /etc/expences/api.env 2>/dev/null; then
  hosts=$(grep '^AllowedHosts=' /etc/expences/api.env | tail -1 | cut -d= -f2-)
  for h in 127.0.0.1 localhost; do case ";$hosts;" in *";$h;"*) ;; *) hosts="$hosts;$h" ;; esac; done
  { grep -v '^AllowedHosts=' /etc/expences/api.env || true; printf 'AllowedHosts=%s\n' "$hosts"; } > /etc/expences/api.env.new
  mv /etc/expences/api.env.new /etc/expences/api.env; chmod 600 /etc/expences/api.env
fi

# Microsoft.Data.SqlClient (SQL Server) does not work in globalization-invariant mode, so the instance needs the ICU libraries.
if ! ldconfig -p | grep -q libicuuc; then
  if command -v dnf >/dev/null; then dnf install -y libicu
  elif command -v yum >/dev/null; then yum install -y libicu
  elif command -v apt-get >/dev/null; then apt-get update -y && apt-get install -y libicu-dev
  fi
fi

id expences &>/dev/null || useradd --system --home-dir "$APP" --shell /usr/sbin/nologin expences
mkdir -p "$APP/releases" "$DATA/Data" "$DATA/logs" /etc/expences
chown -R expences:expences "$DATA"

# New release. The SQLite database and logs live in $DATA so they survive every deployment.
rm -rf "$REL"; mkdir -p "$REL"
cp -a "$SRC/app/." "$REL/"
rm -rf "$REL/Data" "$REL/logs"
ln -s "$DATA/Data" "$REL/Data"; ln -s "$DATA/logs" "$REL/logs"
chmod +x "$REL/CoreAPI.Api"

# Fixed settings, rewritten on every deployment. Secrets stay in /etc/expences/api.env, which you create once by hand (see deploy/README.md).
cat > /etc/expences/base.env <<ENV
ASPNETCORE_ENVIRONMENT=Production
ASPNETCORE_URLS=http://0.0.0.0:$PORT
DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=0
ForwardedHeaders__TrustAll=true
ENV
[ -f /etc/expences/api.env ] || { echo "Missing /etc/expences/api.env (needs at least Jwt__Key). See deploy/README.md." >&2; exit 1; }
chmod 600 /etc/expences/api.env /etc/expences/base.env

install -m 644 "$SRC/deploy/expences-api.service" /etc/systemd/system/expences-api.service
systemctl daemon-reload; systemctl enable expences-api >/dev/null

PREVIOUS=$(readlink -f "$APP/current" 2>/dev/null || true)
switch() { ln -sfn "$1" "$APP/current.new"; mv -T "$APP/current.new" "$APP/current"; systemctl restart expences-api; }
healthy() { for _ in $(seq 1 30); do curl -fsS -o /dev/null "http://127.0.0.1:$PORT/health" && return 0; sleep 2; done; return 1; }

# The instance was first provisioned with a placeholder container (the Microsoft ASP.NET sample) on port 8080.
# nginx sends /api/ there, so it would answer every call with 404 instead of reaching this API. Remove it.
if command -v docker >/dev/null 2>&1 && docker ps -a --format '{{.Names}}' | grep -qx api; then
  echo "Removing the placeholder 'api' container that holds port $PORT"; docker rm -f api >/dev/null
fi

switch "$REL"
if healthy; then
  echo "Release $SHA is healthy."
  ls -dt "$APP"/releases/* | tail -n +6 | xargs -r rm -rf   # keep the 5 newest
else
  echo "Release $SHA failed its health check." >&2
  journalctl -u expences-api -n 40 --no-pager >&2 || true
  if [ -n "$PREVIOUS" ] && [ -d "$PREVIOUS" ]; then echo "Rolling back to $PREVIOUS" >&2; switch "$PREVIOUS"; fi
  exit 1
fi
