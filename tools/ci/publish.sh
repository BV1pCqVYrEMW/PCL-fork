#!/usr/bin/env bash
set -euo pipefail

LOG_FILE="/tmp/publish-step.log"
: > "$LOG_FILE"
exec > >(tee -a "$LOG_FILE") 2>&1

stage() { echo "==> $*"; }

on_exit() {
  local code=$1
  if [ "$code" -eq 0 ]; then return 0; fi
  {
    echo "# Publish failure diagnostics"
    echo
    echo "- exit: ${code}"
    echo "- TAG: ${TAG:-<未设置>}"
    echo "- INPUT_TAG: ${INPUT_TAG:-<空>}"
    echo "- GITHUB_REF: ${GITHUB_REF:-<空>}"
    echo "- GITHUB_REF_NAME: ${GITHUB_REF_NAME:-<空>}"
    echo "- GITHUB_SHA: ${GITHUB_SHA:-<空>}"
    echo "- VERSION: ${VERSION:-<空>}"
    echo "- SOURCE_VERSION: ${SOURCE_VERSION:-<空>}"
    echo "- VERSION_CODE: ${VERSION_CODE:-<空>}"
    echo "- dist files: $(find dist -type f 2>/dev/null | wc -l)"
    echo
    echo '```text'
    cat "$LOG_FILE" || true
    echo '```'
  } > /tmp/publish-diag.md || true
  if [ -n "${GH_TOKEN:-}" ] && [ -n "${REPO:-}" ]; then
    local diag_dir
    diag_dir=$(mktemp -d)
    cp /tmp/publish-diag.md "${diag_dir}/publish-diag.md" || true
    (
      cd "$diag_dir"
      git init -q
      git checkout -qb ci-diag
      git config user.name "PCL-Fork Release Bot"
      git config user.email "github-actions[bot]@users.noreply.github.com"
      git add publish-diag.md
      git commit -q -m "diag: publish failure (exit ${code})"
      git push --force "https://x-access-token:${GH_TOKEN}@github.com/${REPO}.git" ci-diag:refs/heads/ci-diag
    ) || true
  fi
  echo "::error title=发布诊断::code=${code}; TAG=${TAG:-<未设置>}; INPUT_TAG=${INPUT_TAG:-<空>}; REF_NAME=${GITHUB_REF_NAME:-<空>}; VERSION=${VERSION:-<空>}; SOURCE=${SOURCE_VERSION:-<空>}; VCODE=${VERSION_CODE:-<空>}"
}
trap 'on_exit $?' EXIT

stage "校验标签与版本"
TAG="${INPUT_TAG:-${GITHUB_REF_NAME}}"
TAG="${TAG#release/}"
case "$TAG" in
  v*-fork) ;;
  *) echo "::error::发布标签必须形如 vX.X.X-fork：$TAG"; exit 1 ;;
esac
VERSION="${TAG#v}"
VERSION="${VERSION%-fork}"
echo "发布标签：$TAG，版本：$VERSION"

SOURCE_VERSION=$(sed -n 's/.*VersionBaseName As String = "\([^"]*\)".*/\1/p' "Plain Craft Launcher 2/Modules/Base/ModBase.vb" | head -n1)
if [ -z "$SOURCE_VERSION" ]; then echo "::error::未能读取源码 VersionBaseName"; exit 1; fi
if [ "$SOURCE_VERSION" != "$VERSION" ]; then
  echo "::error::标签版本 ${VERSION} 与源码 VersionBaseName ${SOURCE_VERSION} 不一致，请先同步版本号"
  exit 1
fi
VERSION_CODE=$(grep -m1 -oE 'Public Const VersionCode As Integer = [0-9]+' "Plain Craft Launcher 2/Modules/Base/ModBase.vb" | grep -oE '[0-9]+$')
if [ -z "$VERSION_CODE" ]; then echo "::error::未能读取 VersionCode"; exit 1; fi
echo "源码版本：${SOURCE_VERSION}，VersionCode：${VERSION_CODE}"

stage "整理构建产物"
rm -rf release_assets
mkdir -p release_assets
if [ ! -d dist ] || [ -z "$(find dist -type f -name '*.exe' -print -quit 2>/dev/null)" ]; then
  echo "dist 中未找到现成构建产物，回退为 gh run download"
  rm -rf dist
  mkdir -p dist
  gh run download "${GITHUB_RUN_ID}" --repo "$REPO" --dir dist
fi
find dist -type f -name "*.exe" -print
find dist -type f -name "*.exe" -print0 | while IFS= read -r -d '' f; do
  artifact_dir=$(basename "$(dirname "$f")")
  case "$artifact_dir" in
    Debug*) out="Plain Craft Launcher 2_Debug.exe" ;;
    Release*) out="Plain Craft Launcher 2.exe" ;;
    *) out="Plain Craft Launcher 2_${artifact_dir// /-}.exe" ;;
  esac
  cp "$f" "release_assets/${out}"
  echo "产物：${out}"
done
if [ ! -f "release_assets/Plain Craft Launcher 2_Debug.exe" ] || [ ! -f "release_assets/Plain Craft Launcher 2.exe" ]; then
  echo "::error::未找到完整的 Debug/Release 构建产物"
  ls -la dist release_assets
  exit 1
fi
ls -lh release_assets
(cd release_assets && sha256sum *.exe > SHA256SUMS.txt)

stage "生成发布说明"
PREV_TAG=$(git tag --list 'v*-fork' --sort=-v:refname | grep -vx "$TAG" | head -n1 || true)
if git rev-parse -q --verify "refs/tags/${TAG}" >/dev/null 2>&1; then
  RANGE_END="${TAG}"
else
  RANGE_END="HEAD"
  echo "标签 ${TAG} 尚未创建，将基于 main HEAD 生成更新日志（发布时会自动创建标签）"
fi
if [ -n "$PREV_TAG" ]; then
  RANGE="${PREV_TAG}..${RANGE_END}"
  echo "上一版本标签：${PREV_TAG}"
else
  RANGE="${RANGE_END}"
  echo "未找到上一版本标签，使用当前分支历史"
fi
CHANGES=$(git log --no-merges --pretty=format:'- %s' "$RANGE" | grep -vE '^- (chore: 自动更新 update\.json|chore: 清理临时|chore: 临时触发|chore: 移除临时|chore: 应用自动更新)' || true)
if [ -z "$CHANGES" ]; then CHANGES="- 例行更新"; fi
printf '%s\n' "$CHANGES" > /tmp/changes.md
RELEASE_COMMIT=$(git rev-parse HEAD)
cat > /tmp/release_notes.md <<EOF
## PCL-Fork ${VERSION}（正式版）
基于 PCL 的第三方二次创作版本，**非官方作品**。原作者：龙腾猫跃（LTCat），请优先支持[官方版本](https://meloong.com/pcl)。

对应提交：\`${RELEASE_COMMIT}\`
构建工作流：Build #${GITHUB_RUN_ID}（https://github.com/${REPO}/actions/runs/${GITHUB_RUN_ID}）

### 本版改动
${CHANGES}

### 使用说明
- 正版登录已隐藏（Minecraft API 对未审批应用返回 403），请使用离线登录或 authlib-injector 外置登录
- 产物未做代码签名，启动时可能出现 SmartScreen 提示，属正常现象
- Release 包为正式编译配置，Debug 包含调试信息

### 免责声明
本版本为正式发布版本，用户使用产生的所有后果由用户自身承担。
EOF
cat /tmp/release_notes.md

stage "创建 GitHub Release"
if gh release view "$TAG" --repo "$REPO" >/dev/null 2>&1; then
  echo "Release ${TAG} 已存在，跳过创建"
else
  if git rev-parse -q --verify "refs/tags/${TAG}" >/dev/null 2>&1; then
    gh release create "$TAG" release_assets/* \
      --repo "$REPO" --latest \
      --title "PCL-Fork ${VERSION}（正式版）" \
      --notes-file /tmp/release_notes.md
  else
    gh release create "$TAG" release_assets/* \
      --repo "$REPO" --target main --latest \
      --title "PCL-Fork ${VERSION}（正式版）" \
      --notes-file /tmp/release_notes.md
  fi
  echo "已创建正式发布：https://github.com/${REPO}/releases/tag/${TAG}"
fi

stage "校验 GitHub Release 实际资产"
rm -rf verified_assets
mkdir -p verified_assets
gh release download "$TAG" --repo "$REPO" --dir verified_assets --clobber \
  --pattern "Plain Craft Launcher 2.exe" --pattern "Plain Craft Launcher 2_Debug.exe"
if [ ! -f "verified_assets/Plain Craft Launcher 2.exe" ] || [ ! -f "verified_assets/Plain Craft Launcher 2_Debug.exe" ]; then
  echo "::error::未能从 Release 下载校验资产"
  ls -la verified_assets
  exit 1
fi
(cd verified_assets && sha256sum *.exe)

stage "更新 update.json 与 changelog.md"
git config user.name "PCL-Fork Release Bot"
git config user.email "github-actions[bot]@users.noreply.github.com"
git fetch origin main
git rebase origin/main
python3 - "$VERSION" "$VERSION_CODE" "$TAG" "$REPO" <<'PY'
import datetime
import hashlib
import json
import sys
from pathlib import Path

version, version_code, tag, repo = sys.argv[1:5]

def file_sha256(name: str) -> str:
    digest = hashlib.sha256()
    with open(Path("verified_assets") / name, "rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()

update = {
    "version": version,
    "versionCode": int(version_code),
    "zipUrl": f"https://github.com/{repo}/releases/tag/{tag}",
    "changelog": f"https://raw.githubusercontent.com/{repo}/main/changelog.md",
    "channel": "stable",
    "publishedAt": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
    "sha256": {
        "release": file_sha256("Plain Craft Launcher 2.exe"),
        "debug": file_sha256("Plain Craft Launcher 2_Debug.exe"),
    },
}
Path("update.json").write_text(json.dumps(update, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
PY
if ! grep -qE "^##[[:space:]]+${VERSION}([（(]|$)" changelog.md; then
  TODAY=$(TZ=Asia/Shanghai date +%F)
  {
    printf '## %s（%s）\n' "$VERSION" "$TODAY"
    cat /tmp/changes.md
    echo
    cat changelog.md
  } > /tmp/changelog.new
  mv /tmp/changelog.new changelog.md
  echo "已向 changelog.md 顶部追加 ${VERSION} 更新日志"
else
  echo "changelog.md 已包含 ${VERSION} 的更新日志，跳过追加"
fi
if git diff --quiet -- update.json changelog.md; then
  echo "update.json 与 changelog.md 无变化，无需提交"
else
  git add update.json changelog.md
  git commit -m "chore: 自动更新 update.json 至 ${TAG} [skip ci]"
  git push origin HEAD:main
  echo "已推送更新清单：https://raw.githubusercontent.com/${REPO}/main/update.json"
fi
stage "完成"
