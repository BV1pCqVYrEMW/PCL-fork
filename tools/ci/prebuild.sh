#!/usr/bin/env bash
set -euo pipefail
rm -rf prebuild_assets && mkdir -p prebuild_assets
find dist -type f -name '*.exe' -print0 | while IFS= read -r -d '' f; do
  base=$(basename "$f")
  case "$base" in
    *Debug*) cp "$f" "prebuild_assets/Plain Craft Launcher 2_Debug.exe" ;;
    *) cp "$f" "prebuild_assets/Plain Craft Launcher 2.exe" ;;
  esac
done
ls -la dist prebuild_assets
test -f "prebuild_assets/Plain Craft Launcher 2_Debug.exe"
test -f "prebuild_assets/Plain Craft Launcher 2.exe"
cd prebuild_assets
sha256sum *.exe > SHA256SUMS.txt
cat SHA256SUMS.txt
git init -q
git checkout -qb prebuild
git config user.name "PCL-Fork Release Bot"
git config user.email "github-actions[bot]@users.noreply.github.com"
git add -A
git commit -q -m "prebuild ${GITHUB_SHA}"
git push --force "https://x-access-token:${GITHUB_TOKEN}@github.com/${GITHUB_REPOSITORY}.git" prebuild:refs/heads/prebuild