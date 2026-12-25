#!/usr/bin/env bash
# A browser opens a page of https://shop.lab, which calls https://api.lab, over the line of ../line.py:
#   ./cors/run.sh "--rtt 100 --mbit 20" asked|cost|errors|arrives|measure [-- options of the server, see ../lab/Shop.cs]
# Linux, as root, with Playwright. Build the lab first (see ../run.sh).
set -u; here=$(cd "$(dirname "$0")" && pwd); line=$1; shift
jobs=(); while [ $# -gt 0 ] && [ "$1" != "--" ]; do jobs+=("$1"); shift; done; [ $# -gt 0 ] && shift
export LAB_CERTS=${LAB_CERTS:-/tmp/uth-certs}; "$here/../publish/lab" prepare > /dev/null 2>&1
# The browser accepts exactly these three certificates. If it ignored errors instead, it wouldn't remember any answer to a preflight.
export LAB_KEYS=$(for n in live shop.lab evil.lab; do openssl x509 -in "$LAB_CERTS/$n.crt" -pubkey -noout | openssl pkey -pubin -outform der | openssl dgst -sha256 -binary | base64; done | paste -sd,)
unset http_proxy https_proxy HTTP_PROXY HTTPS_PROXY all_proxy ALL_PROXY
exec python3 "$here/../line.py" $line -- bash -c '
  here=$1; options=$2; shift 2
  ip netns exec uth-b "$here/../publish/lab" shop $options > /tmp/uth-shop.log 2>&1 & server=$!
  for i in $(seq 100); do grep -q ready /tmp/uth-shop.log && break; kill -0 $server 2>/dev/null || { cat /tmp/uth-shop.log; exit 1; }; sleep 0.1; done
  case "$1" in measure)      # the page measures by itself, without Playwright
    "${CHROMIUM:-/opt/pw-browsers/chromium}" --headless --no-sandbox --no-proxy-server "--ignore-certificate-errors-spki-list=$LAB_KEYS" --user-data-dir=/tmp/uth-browser "--host-resolver-rules=MAP *.lab 10.77.0.2" https://shop.lab/measure > /dev/null 2>&1 & browser=$!
    for i in $(seq 450); do grep -q "^done" /tmp/uth-shop.log && break; sleep 0.1; done; kill $browser; wait $browser 2>/dev/null; rm -rf /tmp/uth-browser; grep -v "^ready\|^done" /tmp/uth-shop.log;;
  *) node "$here/page.js" "$@";; esac; kill $server; wait $server 2>/dev/null; true' _ "$here" "$*" "${jobs[@]}"
