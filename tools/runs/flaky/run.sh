#!/bin/bash
# Runs the suite many times and counts which tests fail. Build first: dotnet build -c Release
# usage: run.sh <runs> <at-once> <before|after>
runs=${1:-60}; at=${2:-4}; suite=${3:-before}; out=$(mktemp -d)
seq "$runs" | xargs -P "$at" -I{} sh -c "dotnet bin/Release/net10.0/flaky.dll -trait suite=$suite -noColor > $out/{}.txt 2>&1 || echo {} >> $out/red"
red=$( [ -f "$out/red" ] && wc -l < "$out/red" || echo 0 )
echo "$suite: $runs runs, $at at a time: $red red ($(( red * 100 / runs ))%)"
cat "$out"/*.txt | grep -oE 'Flaky\.[A-Za-z.]+[A-Za-z_]+ \[FAIL\]' | sort | uniq -c | sort -rn
[ "$red" -gt 0 ] && for t in $(cat "$out"/*.txt | grep -oE 'Flaky\.[A-Za-z._]+ \[FAIL\]' | sort -u | cut -d' ' -f1); do grep -h -A5 "$t \[FAIL\]" "$out"/*.txt | head -6; done
rm -r "$out"
