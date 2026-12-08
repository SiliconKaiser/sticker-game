#!/usr/bin/env bash
# WebGL build in a batch Editor → local/build/webgl. Takes several minutes. Publish it with web.sh publish.
set -euo pipefail
source "$(dirname "$0")/common.sh"
source "$(dirname "$0")/webgl-player.sh"

out="${build_dir}/webgl"
log="${logs}/webgl-build.log"
require_unlocked
status=0
"${unity_bin}" -batchmode -nographics -projectPath "${root}" -buildTarget WebGL \
  -executeMethod ProjectTools.BuildCommands.BuildWebGL -quit -logFile "${log}" || status=$?
if (( status != 0 )); then
  grep -E 'error CS[0-9]+|Build (Failed|Cancelled)|Exception' "${log}" | sort -u | head -20 >&2 || true
  echo "WebGL build failed (exit ${status}); log: ${log}" >&2
  exit 1
fi
webgl_player_prune_junk "${out}"
webgl_player_complete "${out}" || { echo "WebGL player at ${out} is incomplete; log: ${log}" >&2; exit 1; }
# What was built, for itch-push.sh: "<build number> <commit>", "-dirty" on the commit if the tree had changes.
commit="$(git -C "${root}" rev-parse --short HEAD)"
[[ -z "$(git -C "${root}" status --porcelain)" ]] || commit="${commit}-dirty"
echo "$(tr -d '[:space:]' <"${root}/Assets/_Project/Resources/BuildNumber.txt") ${commit}" >"${out}.version"
echo "WebGL player: ${out} (build $(cut -d' ' -f1 "${out}.version"))"
