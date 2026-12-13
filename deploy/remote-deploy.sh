#!/usr/bin/env bash
# Runs ON the instance (as root, through SSM). Usage: remote-deploy.sh <sha> <extracted-dir> <region> <ssm-param-path>
set -euo pipefail
SHA=$1; SRC=$2; REGION=$3; PARAM_PATH=$4
APP=/opt/spences; DATA=/var/lib/spences; REL=$APP/releases/$SHA; PORT=5100

command -v jq >/dev/null || { dnf install -y jq 2>/dev/null || yum install -y jq 2>/dev/null || apt-get install -y jq; }
id spences &>/dev/null || useradd --system --home-dir "$APP" --shell /usr/sbin/nologin spences
mkdir -p "$APP/releases" "$DATA/Data" "$DATA/logs" /etc/spences
chown -R spences:spences "$DATA"

# New release. The SQLite database and logs live in $DATA so they survive every deployment.
rm -rf "$REL"; mkdir -p "$REL"
cp -a "$SRC/app/." "$REL/"
rm -rf "$REL/Data" "$REL/logs"
ln -s "$DATA/Data" "$REL/Data"; ln -s "$DATA/logs" "$REL/logs"
chmod +x "$REL/CoreAPI.Api"

# Settings: fixed values here, secrets (Jwt__Key, Smtp__Password, S3__BucketName ...) from SSM Parameter Store.
# A parameter named /spences/prod/Jwt__Key becomes the environment variable Jwt__Key.
{
  echo "ASPNETCORE_ENVIRONMENT=Production"
  echo "ASPNETCORE_URLS=http://0.0.0.0:$PORT"
  echo "DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1"
  echo "ForwardedHeaders__TrustAll=true"
  aws ssm get-parameters-by-path --region "$REGION" --path "$PARAM_PATH" --recursive --with-decryption --output json \
    | jq -r '.Parameters[] | "\(.Name | split("/") | last)=\(.Value | @json)"'
} > /etc/spences/api.env.new
chmod 600 /etc/spences/api.env.new; mv /etc/spences/api.env.new /etc/spences/api.env

install -m 644 "$SRC/deploy/spences-api.service" /etc/systemd/system/spences-api.service
systemctl daemon-reload; systemctl enable spences-api >/dev/null

PREVIOUS=$(readlink -f "$APP/current" 2>/dev/null || true)
switch() { ln -sfn "$1" "$APP/current.new"; mv -T "$APP/current.new" "$APP/current"; systemctl restart spences-api; }
healthy() { for _ in $(seq 1 30); do curl -fsS -o /dev/null "http://127.0.0.1:$PORT/health" && return 0; sleep 2; done; return 1; }

switch "$REL"
if healthy; then
  echo "Release $SHA is healthy."
  ls -dt "$APP"/releases/* | tail -n +6 | xargs -r rm -rf   # keep the 5 newest
else
  echo "Release $SHA failed its health check." >&2
  journalctl -u spences-api -n 40 --no-pager >&2 || true
  if [ -n "$PREVIOUS" ] && [ -d "$PREVIOUS" ]; then echo "Rolling back to $PREVIOUS" >&2; switch "$PREVIOUS"; fi
  exit 1
fi
