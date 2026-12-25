#!/usr/bin/env bash
# Runs a job of the lab over the line in line.py: ./run.sh "--rtt 100 --mbit 10 --loss 0" "steps" ["calls" …] [-- options for the server]
# LAB_RESOLV sets the file /etc/resolv.conf on this side of the line, for the runs on names.
# Linux, as root. Build first: dotnet publish lab -c Release -o publish
set -u; here=$(cd "$(dirname "$0")" && pwd); line=$1; shift
jobs=(); while [ $# -gt 0 ] && [ "$1" != "--" ]; do jobs+=("$1"); shift; done; [ $# -gt 0 ] && shift
mkdir -p /etc/netns/uth-a && echo -e "${LAB_RESOLV:-nameserver 10.77.0.2}" > /etc/netns/uth-a/resolv.conf
unset http_proxy https_proxy HTTP_PROXY HTTPS_PROXY all_proxy ALL_PROXY; export LAB_CERTS=${LAB_CERTS:-/tmp/uth-certs}
"$here/publish/lab" prepare > /dev/null 2>&1
exec python3 "$here/line.py" $line -- bash -c '
  here=$1; options=$2; shift 2
  ip -n uth-b addr add 10.77.0.3/32 dev lo      # a second server, for the runs in which one moves
  ip netns exec uth-b "$here/publish/lab" server $options > /tmp/uth-server.log 2>&1 & server=$!
  for i in $(seq 100); do grep -q ready /tmp/uth-server.log && break; kill -0 $server 2>/dev/null || { cat /tmp/uth-server.log; exit 1; }; sleep 0.1; done
  [ -z "${LAB_PORTS:-}" ] || sysctl -qw net.ipv4.ip_local_port_range="$LAB_PORTS"      # for the job "ports"
  for job in "$@"; do echo "== $job"; "$here/publish/lab" $job; done
  kill $server; wait $server 2>/dev/null; grep -v "^ready" /tmp/uth-server.log | head -20' _ "$here" "$*" "${jobs[@]}"
