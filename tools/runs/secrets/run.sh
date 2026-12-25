#!/usr/bin/env bash
# A key was committed and taken out again in the next commit. Who can still find it?
# Everything happens in a throwaway repository; the key is made up.
#
#   ./run.sh            wants git and git-filter-repo (pip install git-filter-repo)
set -euo pipefail
export GIT_CONFIG_GLOBAL=/dev/null GIT_AUTHOR_NAME=nora GIT_AUTHOR_EMAIL=nora@shop.example GIT_COMMITTER_NAME=nora GIT_COMMITTER_EMAIL=nora@shop.example FILTER_BRANCH_SQUELCH_WARNING=1
KEY="uth_live_4f9c1b7e2a6d8035"
W=$(mktemp -d); trap 'rm -rf "$W"' EXIT; cd "$W"
took() { local a b; a=$(date +%s%N); "$@"; b=$(date +%s%N); T=$(( (b - a) / 1000000 )); }
finds() { git -C "$1" log --all --oneline -S"uth_live_" | wc -l; }

git init -q -b main server; cd server
mkdir -p src; echo '{ "Payments": { "Url": "https://api.payments.example" } }' > appsettings.json; git add -A; git commit -qm "The first commit"
for i in $(seq 1 600); do echo "line $i" >> "src/file$((i % 40)).cs"; git add -A; git commit -qm "Change $i"
  if [ "$i" = 300 ]; then
    echo "{ \"Payments\": { \"Url\": \"https://api.payments.example\", \"Key\": \"$KEY\" } }" > appsettings.json; git commit -qam "Payments work"; LEAK=$(git rev-parse --short HEAD)
    git -C "$W" clone -q server colleague                                        # somebody fetches in these ten minutes
    echo '{ "Payments": { "Url": "https://api.payments.example" } }' > appsettings.json; git commit -qam "Oops, take the key out again"
  fi
done
echo "commits: $(git rev-list --count HEAD)"
echo "in the files of today: $(grep -rl "uth_live_" --exclude-dir=.git . | wc -l) hits"
took finds . > ../found; echo "in the history: $(cat ../found) commits mention it, found in $T ms"
echo "whoever knows the commit: $(git show "$LEAK:appsettings.json")"

git clone -q "$W/server" "$W/clean" --no-local; cd "$W/clean"
took git filter-repo --quiet --force --replace-text <(echo "$KEY==>***removed***") > /dev/null 2>&1
echo "history rewritten in $T ms: $(finds .) commits mention it; $(comm -12 <(git -C "$W/server" rev-list HEAD | sort) <(git rev-list HEAD | sort) | wc -l) of $(git rev-list --count HEAD) commits still have their old number"
echo "the colleague's copy: $(finds "$W/colleague") commit"
cd "$W/colleague"; echo "one more line" >> src/file1.cs; git commit -qam "My work"; git remote add clean "$W/clean"; git fetch -q clean; git merge -q --allow-unrelated-histories -X ours -m "Merge" clean/main > /dev/null 2>&1 || git commit -qam "Merge" || true
git -C "$W/clean" config receive.denyCurrentBranch ignore; git push -q clean HEAD:main
echo "after the colleague's next push, the cleaned repository: $(finds "$W/clean") commit(s) again"

# stop it before it's a commit: look at what's about to be committed
cd "$W/server"; cat > .git/hooks/pre-commit <<'HOOK'
#!/usr/bin/env bash
if git diff --cached -U0 | grep -E '^\+.*(_live_[0-9a-f]{16}|-----BEGIN [A-Z ]*PRIVATE KEY|Password=[^;{$]{6,})' ; then echo "this looks like a secret" >&2; exit 1; fi
HOOK
chmod +x .git/hooks/pre-commit; echo "{ \"Key\": \"$KEY\" }" > appsettings.json; git add -A
a=$(date +%s%N); if git commit -qm "Payments work" > /dev/null 2> "$W/said"; then echo "committed"; else echo "a check before the commit: \"$(cat "$W/said")\", after $(( ($(date +%s%N) - a) / 1000000 )) ms"; fi
