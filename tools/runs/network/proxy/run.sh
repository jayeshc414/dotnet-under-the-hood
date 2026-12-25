#!/usr/bin/env bash
# nginx and YARP in front of a few apps, over the line of ../line.py: ./proxy/run.sh "--rtt 20 --mbit 100" caller gateway balance idle company
# or, about connections that stay open: upgrade quiet events cut return deploy
# Linux, as root, with nginx (apt install nginx-light). Build the lab first (see ../run.sh).
set -u; here=$(cd "$(dirname "$0")" && pwd); line=$1; shift
mkdir -p /etc/netns/uth-a /tmp/uth-nginx && echo "nameserver 10.77.0.2" > /etc/netns/uth-a/resolv.conf
unset http_proxy https_proxy HTTP_PROXY HTTPS_PROXY all_proxy ALL_PROXY no_proxy NO_PROXY SSL_CERT_FILE SSL_CERT_DIR; export LAB_CERTS=/tmp/uth-certs; "$here/../publish/lab" prepare > /dev/null 2>&1
exec python3 "$here/../line.py" $line -- bash -c '
  here=$1; shift; ip -n uth-b addr add 10.77.0.3/32 dev lo
  ip netns exec uth-b "$here/../publish/lab" behind > /tmp/uth-behind.log 2>&1 & apps=$!
  for i in $(seq 100); do grep -q ready /tmp/uth-behind.log && break; kill -0 $apps 2>/dev/null || { cat /tmp/uth-behind.log; exit 1; }; sleep 0.1; done
  ip netns exec uth-b nginx -c "$here/nginx.conf" 2> /tmp/uth-nginx/start.log & front=$!; sleep 0.5; kill -0 $front 2>/dev/null || cat /tmp/uth-nginx/start.log
  for job in "$@"; do echo "== $job"; "$here/../publish/lab" $job; done
  kill $front $apps; wait $front $apps 2>/dev/null; true' _ "$here" "$@"
