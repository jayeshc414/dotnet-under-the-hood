#!/usr/bin/env bash
# Linux, as root, with Docker. ./lab.sh out | doctor | waf [1-4] [remark | watch] | service | offline | scan
set -euo pipefail
cd "$(dirname "$0")"
bin=${BIN:-bin/Release/net10.0/onsite}
work=${WORK:-$(mktemp -d)}          # for what's published and packed

in_a_network_of_its_own() {   # a namespace with a firewall that drops, one that refuses, and a name server
  ip netns del onsite 2>/dev/null || true; ip netns add onsite; mkdir -p /etc/netns/onsite; echo "nameserver 127.0.0.53" > /etc/netns/onsite/resolv.conf
  ip netns exec onsite ip link set lo up
  ip netns exec onsite iptables -A OUTPUT -d 127.0.0.11 -j DROP
  ip netns exec onsite iptables -A OUTPUT -d 127.0.0.12 -j REJECT --reject-with icmp-admin-prohibited
  for a in 7 9 11 12 13 21; do ip netns exec onsite ip addr add 10.4.2.$a/32 dev lo; done
  ip netns exec onsite iptables -A OUTPUT -d 10.4.2.9 -j DROP
  ip netns exec onsite "$bin" "$@" || true; ip netns del onsite; rm -r /etc/netns/onsite
}

waf() {   # OWASP's core rule set in front of a small program. $1: how strict (1-4); $2: "remark" with the exception for one field, "watch" only writes down what it would refuse
  local more=(); docker rm -f onsite-waf >/dev/null 2>&1 || true
  case "${2:-}" in
    remark) more=(-v "$PWD/waf/remark.conf:/etc/modsecurity.d/owasp-crs/rules/REQUEST-900-EXCLUSION-RULES-BEFORE-CRS.conf:ro" -e "ALLOWED_METHODS=GET HEAD POST OPTIONS PUT PATCH DELETE") ;;
    watch) more=(-e MODSEC_RULE_ENGINE=DetectionOnly) ;;
  esac
  docker run -d --name onsite-waf -p 8099:8080 --add-host back:host-gateway -e BACKEND=http://back:9100 -e "BLOCKING_PARANOIA=${1:-1}" -e "DETECTION_PARANOIA=${1:-1}" "${more[@]}" owasp/modsecurity-crs:nginx-alpine >/dev/null
  until curl -s --noproxy '*' -o /dev/null http://localhost:8099/; do sleep 0.5; done
  "$bin" waf; echo "more than 5 points, says its log: $(docker logs onsite-waf 2>&1 | grep -c '"ruleId":"949110"')"; docker rm -f onsite-waf >/dev/null
}

box() { docker exec onsite-box "$@"; }
unit() { docker exec -i onsite-box tee "/etc/systemd/system/$1.service" >/dev/null; }
anna() { docker exec onsite-box su - anna -s /bin/bash -c "$1" 2>&1 | head -"${2:-1}" | cut -c1-110; }

service() {   # the same files, started by hand and by the system; a database that comes later; who can do what; who can read the password
  docker build -q -t onsite-box box >/dev/null; docker rm -f onsite-box >/dev/null 2>&1 || true
  dotnet publish -c Release -r linux-x64 --self-contained -o "$work/self" --nologo -v q
  docker run -d -t --name onsite-box -e container=docker --tmpfs /run --tmpfs /run/lock --tmpfs /tmp --cap-add SYS_ADMIN --cgroupns=private --security-opt apparmor=unconfined --security-opt seccomp=unconfined onsite-box >/dev/null; sleep 4
  box mount --make-rshared /; docker cp -q "$work/self/." onsite-box:/opt/portal; echo '{}' | docker exec -i onsite-box tee /opt/portal/appsettings.json >/dev/null; box chown -R root:root /opt/portal; box chmod -R go-w /opt/portal

  printf '[Service]\nType=oneshot\nUser=portal\nExecStart=/opt/portal/onsite whoami\n' | unit who
  printf '[Service]\nType=oneshot\nUser=portal\nWorkingDirectory=/opt/portal\nEnvironment=LANG=de_DE.UTF-8\nEnvironment=HTTPS_PROXY=http://proxy.corp.example:3128\nExecStart=/opt/portal/onsite whoami\n' | unit who2
  local db='Environment=Portal__Database=127.0.0.1:1433'
  for pause in 0 1 2 5; do printf '[Service]\nType=notify\nUser=portal\n%s Portal__Url=http://127.0.0.1:508%s\nExecStart=/opt/portal/onsite serve\nRestart=on-failure\n%s\n' "$db" "$pause" "$([ $pause = 0 ] || echo "RestartSec=$pause")" | unit "loop$pause"; done
  local lock=(User=portal StateDirectory=portal ProtectSystem=strict ProtectHome=true PrivateTmp=true NoNewPrivileges=true CapabilityBoundingSet=)
  for n in 0 1 7; do { echo '[Service]'; [ $n = 0 ] || printf '%s\n' "${lock[@]:0:$n}"; echo 'Type=oneshot'; echo 'ExecStart=/usr/local/bin/try.sh'; } | unit "try$n"; { echo '[Service]'; [ $n = 0 ] || printf '%s\n' "${lock[@]:0:$n}"; echo 'Type=notify'; echo 'ExecStart=/opt/portal/onsite serve'; } | unit "safe$n"; done
  printf '[Service]\nUser=portal\nEnvironment="PORTAL_Sql__Password=Winter;2009!"\nExecStart=/opt/portal/onsite serve\n' | unit pw2
  printf '[Service]\nUser=portal\nEnvironmentFile=/etc/portal/secrets.env\nExecStart=/opt/portal/onsite serve\n' | unit pw3
  printf '[Service]\nUser=portal\nLoadCredential=Sql__Password:/etc/portal/secrets/sql\nExecStart=/opt/portal/onsite serve\n' | unit pw4
  box systemctl daemon-reload

  echo "--- started by Anna"; anna 'cd /opt/portal && ./onsite whoami' 20; for u in who who2; do echo "--- as a service ($u)"; box systemctl start $u; box journalctl -u $u -o cat --no-pager | grep -v "systemd\|^Start\|^Finish"; done
  echo "--- the database comes after 40 seconds"; docker exec -d onsite-box sh -c 'sleep 40; exec /opt/portal/onsite listen'; for p in 0 1 2 5; do box systemctl start --no-block "loop$p"; done; sleep 55
  for p in 0 1 2 5; do echo "RestartSec=$([ $p = 0 ] && echo "100ms (nothing said)" || echo "$p"): $(box systemctl is-active "loop$p" || true) after $(box systemctl show "loop$p" -p NRestarts --value) restarts"; box systemctl stop "loop$p"; done
  echo "a,b" | docker exec -i onsite-box tee /tmp/invoice.csv >/dev/null; echo "--- somebody has got into the program"; for n in 0 1 7; do box systemctl start "try$n"; box journalctl -u "try$n" -o cat --no-pager | grep -E '^as |^  (yes|no)'; box systemd-analyze security "safe$n.service" --no-pager 2>/dev/null | tail -1; done
  echo "--- the password"; for u in pw2 pw3 pw4; do box systemctl start $u; sleep 1.5; echo "$u: Anna asks systemctl: $(anna "systemctl show $u -p Environment"); in the variables of the program: $(box sh -c "tr '\\0' '\\n' < /proc/$(box systemctl show $u -p MainPID --value)/environ | grep -c Winter" || true); it got $(box curl -s http://127.0.0.1:5080/password)"; box systemctl stop $u; done
  echo "Anna reads the files: $(anna 'cat /etc/portal/secrets.env'); $(anna 'cat /etc/portal/secrets/sql')"; docker rm -f onsite-box >/dev/null
}

size() { docker exec onsite-registry sh -c 'du -sb /var/lib/registry/docker/registry/v2/blobs 2>/dev/null || echo 0' | cut -f1; }

offline() {   # five bare systems; a file with one wrong byte; how much travels to a registry in the house
  dotnet publish -c Release -r linux-x64 --self-contained -o "$work/self" --nologo -v q; echo "--- with .NET inside, on five bare systems"
  for i in centos:7 debian:9 alpine:3.21 rockylinux:8 ubuntu:24.04; do said=$(docker run --rm -v "$work/self:/p:ro" "$i" /p/onsite whoami 2>&1 || true); printf '%-14s %s\n' "$i" "$(grep -m1 -oiE "version .(GLIBC|GLIBCXX)_[0-9.]+' not found|Couldn't find a valid ICU package|no such file or directory" <<< "$said" || echo runs)"; done

  rm -rf "$work/one" "$work/two"; mkdir -p "$work/one/app" "$work/two/others" "$work/two/ours"; dotnet publish -c Release -r linux-x64 --no-self-contained -o "$work/one/app" --nologo -v q; cp -r "$work/one/app/." "$work/two/others"; for f in "$work"/two/others/onsite*; do mv "$f" "$work/two/ours/"; done
  docker rm -f onsite-registry >/dev/null 2>&1 || true; docker run -d --name onsite-registry -p 5000:5000 registry:2 >/dev/null; sleep 2; echo "--- to a registry in the house"
  for way in one two; do
    cp layers/$way.Dockerfile "$work/$way/Dockerfile"; docker build -q -t localhost:5000/$way:1 "$work/$way" >/dev/null; local before=$(size); docker push -q localhost:5000/$way:1 >/dev/null; local first=$(size)
    if [ $way = one ]; then printf ' ' >> "$work/one/app/onsite.runtimeconfig.json"; else printf ' ' >> "$work/two/ours/onsite.runtimeconfig.json"; fi
    docker build -q -t localhost:5000/$way:2 "$work/$way" >/dev/null; docker push -q localhost:5000/$way:2 >/dev/null; echo "$way COPY: the first version $((first - before)) bytes, the next one $(($(size) - first))"
  done; docker rm -f onsite-registry >/dev/null

  echo "--- as a file, and one byte is wrong"
  dotnet publish -c Release -r linux-x64 --no-self-contained /t:PublishContainer -p:ContainerArchiveOutputPath="$work/portal.tar" -p:ContainerBaseImage=mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra -p:ContainerRepository=portal -p:ContainerImageTag=1.9 --nologo -v q
  (cd "$work"; sha256sum portal.tar > SHA256SUMS); read -r block bytes < <(tar -tvRf "$work/portal.tar" | grep 'layer.tar$' | tail -1 | awk '{ print $2 + 0, $5 }')      # the last layer is the program itself
  printf '\xff' | dd of="$work/portal.tar" bs=1 seek=$(((block + 1) * 512 + bytes / 2)) conv=notrunc status=none
  local code=0; docker load -i "$work/portal.tar" 2>&1 || code=$?; echo "docker load: exit code $code; on the list: $(docker images portal --format '{{.Repository}}:{{.Tag}} {{.Size}}')"; docker rmi -f portal:1.9 >/dev/null; (cd "$work"; sha256sum -c SHA256SUMS 2>&1 || true)
}

scan() {   # the same scanner, three base images, and a statement that it can read. The list of weaknesses changes every day
  local list=${TRIVY:-$work/trivy}; mkdir -p "$list" "$work/in"; cp vex/portal.openvex.json "$work/in/"
  [ -e "$list/db/trivy.db" ] || docker run --rm -v "$list:/root/.cache/trivy" aquasec/trivy:latest image --download-db-only -q; echo "list of $(grep -oE '"UpdatedAt":"[^T]+' "$list/db/metadata.json" | cut -d'"' -f4)"
  look() { docker run --rm --network none -v "$work/in:/in:ro" -v "$list:/root/.cache/trivy" aquasec/trivy:latest image --input /in/image.tar --skip-db-update --skip-java-db-update --offline-scan --scanners vuln -q "$@" 2>/dev/null | grep '^Total' | paste -sd' '; }
  for i in 9.0 10.0 10.0-noble-chiseled-extra; do docker save "mcr.microsoft.com/dotnet/aspnet:$i" -o "$work/in/image.tar"; echo "aspnet:$i  $(look)"; [ "$i" != 9.0 ] || echo "  and with the statement  $(look --vex /in/portal.openvex.json)"; done
}

case "${1:-}" in
  out | doctor) in_a_network_of_its_own "$1" ;;
  waf) waf "${2:-1}" "${3:-}" ;;
  service) service ;;
  offline) offline ;;
  scan) scan ;;
  *) sed -n 2p "$0" ;;
esac
