#!/usr/bin/env bash
# Deploys the page with the IndexNow key from the server's settings (IndexNow= in ~/.config/highsaber.env, or $HIGHSABER_ENV),
# then tells search engines that it changed. Without a key it only deploys. See docs/HOSTING.md
set -euo pipefail
cd "$(dirname "$0")"
key=$(sed -n 's/^IndexNow=//p' "${HIGHSABER_ENV:-$HOME/.config/highsaber.env}" 2>/dev/null | tail -1 | tr -d '\r')
host=$(sed -n 's/.*pattern = "\([^"]*\)".*/\1/p' wrangler.toml | head -1)
find public -maxdepth 1 -name '*.txt' ! -name robots.txt -delete
if [[ "$key" =~ ^[A-Za-z0-9-]{8,128}$ ]]; then printf '%s' "$key" > "public/$key.txt"; else key=""; fi
trap 'find public -maxdepth 1 -name "*.txt" ! -name robots.txt -delete' EXIT
npx --yes wrangler deploy
[ -n "$key" ] || exit 0
urls=$(sed -n 's:.*<loc>\(.*\)</loc>.*:"\1":p' public/sitemap.xml | paste -sd, -)
sleep 5
status=$(curl -s -o /dev/null -w '%{http_code}' -X POST https://api.indexnow.org/indexnow -H 'Content-Type: application/json; charset=utf-8' \
  --data "{\"host\":\"$host\",\"key\":\"$key\",\"keyLocation\":\"https://$host/$key.txt\",\"urlList\":[$urls]}")
echo "IndexNow for $host: $status"
