#!/usr/bin/env bash
# Updates the local "upstream" branch from the original MappingTheRealm.
#
# The original uses SHA-256 object ids and this repository SHA-1, so Git cannot
# fetch one into the other. The history is converted instead. The conversion
# always gives the same commit ids, so "git merge upstream" works as usual.
#
# Usage (Git Bash on Windows works too):
#   tools/sync-upstream.sh
#   git merge upstream
set -euo pipefail

url=${UPSTREAM_URL:-https://github.com/PunishXIV/MappingTheRealm}
cd "$(git rev-parse --show-toplevel)"
if [ "$(git symbolic-ref --short -q HEAD || true)" = upstream ]; then
  echo "Switch to your own branch first; this rewrites the upstream branch." >&2
  exit 1
fi

# Documents where the code comes from. Fetching from it directly cannot work.
git remote get-url upstream >/dev/null 2>&1 || git remote add upstream "$url"
git config remote.upstream.skipFetchAll true

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
git clone -q --bare "$url" "$work/original"
branch=$(git -C "$work/original" symbolic-ref --short HEAD)

options=(--reencode=yes)
# Newer Git versions export commit signatures, which would change the ids.
if git -C "$work/original" fast-export --signed-commits=strip "$branch~0..$branch" >/dev/null 2>&1; then
  options+=(--signed-commits=strip)
fi

git init -q --bare --object-format=sha1 "$work/converted"
git -C "$work/original" fast-export "${options[@]}" "$branch" | git -C "$work/converted" fast-import --quiet

old=$(git rev-parse -q --verify refs/heads/upstream || true)
git fetch -q "$work/converted" "+refs/heads/$branch:refs/heads/upstream"
new=$(git rev-parse refs/heads/upstream)

if [ -z "$(git merge-base HEAD upstream || true)" ]; then
  echo "The converted history does not connect to this branch. Do not merge it." >&2
  exit 1
fi
if [ "$old" = "$new" ]; then echo "Already up to date."; fi
git log --oneline HEAD..upstream
echo "Next: git merge upstream"
