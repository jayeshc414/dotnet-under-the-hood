#!/usr/bin/env bash
# A real browser loads a page with 100 small files over HTTP/1.1, HTTP/2 and HTTP/3, over the line of ../line.py:
#   ./versions/run.sh "--rtt 100 --mbit 20 --loss 2 --seed 1" [first] [page] [loss] [busy]
# Linux, as root, with Caddy (apt install caddy) and Playwright. Build the lab first, it makes the certificates.
set -u; here=$(cd "$(dirname "$0")" && pwd); line=$1; shift
export LAB_TCP=${LAB_TCP:-reno} LAB_CERTS=${LAB_CERTS:-/tmp/uth-certs} LAB_FILES=/tmp/uth-files XDG_DATA_HOME=/tmp/uth-caddy
[ -f "$LAB_CERTS/live.crt" ] || "$here/../publish/lab" prepare > /dev/null 2>&1
mkdir -p "$LAB_FILES"; for i in $(seq 0 99); do [ -f "$LAB_FILES/$i.bin" ] || head -c 8000 /dev/urandom > "$LAB_FILES/$i.bin"; done; echo '<!doctype html><title>ok</title><p>ok' > "$LAB_FILES/index.html"; head -c 500 /dev/zero | tr '\0' x > "$LAB_FILES/small.txt"
unset http_proxy https_proxy HTTP_PROXY HTTPS_PROXY all_proxy ALL_PROXY
exec python3 "$here/../line.py" $line -- bash -c '
  here=$1; shift
  ip netns exec uth-b sysctl -qw net.ipv4.tcp_congestion_control=${LAB_TCP:-reno}      # reno: the rule for slowing down that Caddy uses for HTTP/3
  ip netns exec uth-b caddy run --config "$here/Caddyfile" --adapter caddyfile > /tmp/uth-caddy.log 2>&1 & server=$!
  sleep 1.5; kill -0 $server 2>/dev/null || { cat /tmp/uth-caddy.log; exit 1; }
  node "$here/page.js" "$@"; kill $server; wait $server 2>/dev/null; true' _ "$here" "$@"
