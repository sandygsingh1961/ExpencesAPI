#!/usr/bin/env bash
# One-time server migration after the rename Spences -> Expences. Run it BEFORE the next deployment.
#   On the API server:   sudo bash migrate-to-expences.sh api
#   On the web server:   sudo bash migrate-to-expences.sh web
# It only renames folders, the service and the service user, and keeps all data and settings.
set -euo pipefail
move() { [ -e "$1" ] && [ ! -e "$2" ] && mv "$1" "$2" && echo "moved $1 -> $2" || true; }

case "${1:-}" in
  api)
    systemctl stop spences-api 2>/dev/null || true
    systemctl disable spences-api 2>/dev/null || true
    rm -f /etc/systemd/system/spences-api.service
    move /opt/spences /opt/expences
    move /var/lib/spences /var/lib/expences
    move /etc/spences /etc/expences
    # the "current" link and the settings files still contain the old paths
    [ -L /opt/expences/current ] && ln -sfn "$(readlink /opt/expences/current | sed 's#/opt/spences#/opt/expences#')" /opt/expences/current
    [ -d /etc/expences ] && sed -i 's#/spences#/expences#g; s#spences-api#expences-api#g; s#spences-app#expences-app#g' /etc/expences/*.env 2>/dev/null || true
    if id spences &>/dev/null; then
      groupmod -n expences spences 2>/dev/null || true
      usermod -l expences -d /opt/expences spences 2>/dev/null || true
    fi
    chown -R expences:expences /var/lib/expences 2>/dev/null || true
    systemctl daemon-reload
    echo "API server ready. Run the deployment now: it installs and starts expences-api."
    echo "Everyone is logged out once, because the token issuer changed to expences-api."
    ;;
  web)
    move /var/www/spences /var/www/expences
    install -d /var/www/expences
    if docker inspect web >/dev/null 2>&1; then
      IMAGE="$(docker inspect -f '{{.Config.Image}}' web)"
      CONF="$(docker inspect -f '{{range .Mounts}}{{if eq .Destination "/etc/nginx/conf.d/default.conf"}}{{.Source}}{{end}}{{end}}' web)"
      docker rm -f web >/dev/null
      docker run -d --name web --restart always -p 80:80 -p 443:443 \
        ${CONF:+-v "$CONF":/etc/nginx/conf.d/default.conf:ro} \
        -v /var/www/expences:/usr/share/nginx/html:ro \
        -v /var/www/certbot:/var/www/certbot:ro \
        -v /etc/letsencrypt:/etc/letsencrypt:ro "$IMAGE" >/dev/null
      echo "web container restarted with /var/www/expences"
    fi
    for f in /etc/nginx/sites-available/spences /etc/nginx/sites-enabled/spences; do
      [ -e "$f" ] && move "$f" "${f/spences/expences}"
    done
    [ -f /etc/nginx/sites-available/expences ] && sed -i 's#/var/www/spences#/var/www/expences#' /etc/nginx/sites-available/expences && nginx -t && systemctl reload nginx || true
    echo "Web server ready. Run the app deployment."
    ;;
  *) echo "usage: sudo bash migrate-to-expences.sh api|web" >&2; exit 1 ;;
esac
