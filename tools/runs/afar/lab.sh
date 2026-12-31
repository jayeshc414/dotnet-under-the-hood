#!/usr/bin/env bash
# Linux, as root, with Docker, and SQL Server 2025 in a container called uth-sql (see ../moving). PASSWORD=... ./lab.sh slow [ms] | measure | dump | symbols
set -euo pipefail; cd "$(dirname "$0")"; work=${WORK:-$(mktemp -d)}; bin=$PWD/bin/Release/net10.0/afar; export DOTNET_ROOT=${DOTNET_ROOT:-$(dirname "$(readlink -f "$(command -v dotnet)")")}
[ -x "$bin" ] || dotnet build -c Release --nologo -v q
sql=$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "${DB:-uth-sql}"); user="User Id=sa;Password=${PASSWORD:-}"
far() { WIRE="14999 $sql 1433 $1" "$bin" wire >/dev/null & wire=$!; trap 'kill $wire 2>/dev/null' EXIT; sleep 1; }   # every byte to and from the database comes later

slow() {   # the same page, first next to the database, then with some milliseconds in between
  SQL="Server=$sql,1433;$user" "$bin" setup slow; for ms in "$@"; do echo; echo "--- and now $ms ms further away"; far "$ms"; SQL="Server=localhost,14999;$user" "$bin" slow; kill "$wire"; done
}

measure() {   # eight numbers in three containers: next to the database; the same machine after the database has moved to another town; and with half a processor, the database far away and a first name server that says nothing
  far 9; printf 'nameserver 127.0.0.3\n' > "$work/here.conf"; printf 'nameserver 127.0.0.2\nnameserver 127.0.0.3\n' > "$work/there.conf"
  one() { local name=$1 to=$2; shift 2; docker run --rm "$@" -e "SQL=Server=$to;$user" -e NAME=prices.corp.example -v "$PWD/bin/Release/net10.0:/app:ro" -v "$work/$name.conf:/etc/resolv.conf:ro" --entrypoint sh mcr.microsoft.com/dotnet/sdk:10.0 -c "(dotnet /app/afar.dll names > /dev/null &); sleep 2; echo '== $name'; dotnet /app/afar.dll measure" | grep -v "^$\|== measure"; }
  cp "$work/here.conf" "$work/moved.conf"; one here "$sql,1433"; one moved "172.17.0.1,14999"; one there "172.17.0.1,14999" --cpus 0.6 --memory 2g
}

dump() {   # a program that stands still: three looks at its threads, and four kinds of dumps with what comes with every .NET
  local tools=${UTH_TOOLS:-$HOME/.dotnet/tools} look; look=$(ls -d "$DOTNET_ROOT"/shared/Microsoft.NETCore.App/10.*/createdump | tail -1); local file variable; file=$(head -c 9 /dev/urandom | base64); variable=$(head -c 9 /dev/urandom | base64); local find=("buyers=@shop.example" "streets=Lindenstr." "the password from a file=$file" "the one from a variable=$variable")
  printf '%s' "$file" > "$work/secret"; SECRET="$work/secret" PORTAL_Sql__Password="$variable" "$bin" hang > "$work/hang.txt" & local pid=$!; trap "kill $pid 2>/dev/null" EXIT; sleep 11; cat "$work/hang.txt"
  echo "== three looks"; for i in 1 2 3; do local t=$(date +%s%N); "$tools/dotnet-stack" report -p $pid > "$work/look$i.txt"; echo "look $i: $((($(date +%s%N) - t) / 1000000)) ms, $(grep -c '^Thread' "$work/look$i.txt") threads, in Hang.Print: $(grep -c 'Hang.Print' "$work/look$i.txt"), waiting for a lock: $(grep -c 'Monitor.*Enter' "$work/look$i.txt"), reading from a socket: $(grep -c 'NetworkStream.Read' "$work/look$i.txt")"; sleep 1; done
  echo "== four kinds, with $look"; for kind in triage normal withheap full; do
    local before; before=$(grep -c "stood still" "$work/hang.txt" || true); local t=$(date +%s%N); "$look" "--$kind" -f "$work/$kind.dmp" $pid > /dev/null; local ms=$((($(date +%s%N) - t) / 1000000)); sleep 0.3
    echo "$kind: $(($(stat -c %s "$work/$kind.dmp") / 1048576)) MB, $ms ms, $(tail -n +$((before + 1)) <(grep "stood still" "$work/hang.txt") | tail -1)"
    python3 -I inside.py "$work/$kind.dmp" "${find[@]}"
    "$tools/dotnet-dump" analyze "$work/$kind.dmp" -c "setsymbolserver -disable" -c "clrstack -all" -c "syncblk" -c "dumpheap -stat -type Order" -c exit > "$work/$kind.txt" 2>&1 || true
    echo "   answers: where everybody stands $(grep -c 'Hang.Print' "$work/$kind.txt") times; who holds the lock: $(grep -A2 'SyncBlock Owner\|Owning Thread' "$work/$kind.txt" | grep -c Hang\\\|System.Object); orders in memory: $(grep 'Hang+Order$' "$work/$kind.txt" | awk '{print $2}' | head -1); $(wc -c < "$work/$kind.txt") bytes of text"; python3 -I inside.py "$work/$kind.txt" "${find[@]}"; done; echo "== the text of a look"; python3 -I inside.py "$work/look1.txt" "${find[@]}"
  kill $pid
}

symbols() {   # a stack trace without lines, and what becomes of it at home, with the right files and with the wrong ones
  for v in 1 2; do cp -r "symbols/v$v" "$work/"; cp symbols/portal.csproj "$work/v$v/"; dotnet build -c Release --nologo -v q "$work/v$v" >/dev/null; mkdir -p "$work/kept/$v"; cp "$work/v$v/bin/Release/net10.0/portal.dll" "$work/v$v/bin/Release/net10.0/portal.pdb" "$work/kept/$v/"; done
  mkdir -p "$work/there" "$work/home"; cp "$work/kept/1/portal.dll" "$work/v1/bin/Release/net10.0/portal.runtimeconfig.json" "$work/there/"; echo "== with the pdb"; dotnet "$work/v1/bin/Release/net10.0/portal.dll" | grep Invoice; echo "== without"; dotnet "$work/there/portal.dll" | grep Invoice
  sed -i 's/"configProperties": {/"configProperties": {\n      "Switch.System.Diagnostics.StackTrace.ShowILOffsets": true,/' "$work/there/portal.runtimeconfig.json"; echo "== without, but with offsets"; dotnet "$work/there/portal.dll" > "$work/home/trace.txt"; grep Invoice "$work/home/trace.txt"
  for v in 1 2; do echo "== looked up in version 1.$v, by hand"; ANYWAY=1 TRACE="$work/home/trace.txt" KEPT="$work/kept/$v" "$bin" lines | tail -n +3; done
  cd "$work/home"; for v in 1 2; do echo "== looked up in version 1.$v, with dotnet-stack $("${UTH_STACK:-dotnet-stack}" --version | cut -d+ -f1)"; "${UTH_STACK:-dotnet-stack}" symbolicate trace.txt -d "../kept/$v" -c 2>/dev/null | grep "at Invoice" | sed "s|$work/||"; done; grep -n "line 2[0-9]\|" "$work/v2/Program.cs" | sed -n 22,23p; ls -l "$work/kept/1" | awk 'NR>1{print $5, $9}'
}

case "${1:-}" in slow) shift; slow "${@:-9}" ;; measure) measure ;; symbols) symbols ;; dump) dump ;; *) sed -n 2p "$0" ;; esac
