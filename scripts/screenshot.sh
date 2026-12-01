#!/usr/bin/env bash
# Builds a Linux player and runs it on a virtual display (Xvfb, software rendering), saving screenshots of the real
# composited frame (UI included) to local/screenshots/<timestamp>/. Linux only.
# Usage: screenshot.sh [--frames 30,120] [--scene Assets/Path/Scene.unity] [--size 1280x720] [--no-build]
#                      [-- extra player args]
set -euo pipefail
source "$(dirname "$0")/common.sh"

frames="60"; scene=""; size="1280x720"; build=1; extra=()
while [[ $# -gt 0 ]]; do
  case "$1" in
    --frames) frames="$2"; shift 2 ;;
    --scene) scene="$2"; shift 2 ;;
    --size) size="$2"; shift 2 ;;
    --no-build) build=0; shift ;;
    --) shift; extra=("$@"); break ;;
    *) echo "Unknown argument: $1" >&2; exit 2 ;;
  esac
done
command -v xvfb-run >/dev/null || { echo "xvfb-run is missing: sudo apt install xvfb" >&2; exit 1; }

player="${build_dir}/linux/Game.x86_64"
if (( build )); then
  require_unlocked
  status=0
  "${unity_bin}" -batchmode -nographics -projectPath "${root}" -buildTarget Linux64 \
    -executeMethod ProjectTools.BuildCommands.BuildLinuxForScreenshots -quit \
    -logFile "${logs}/screenshot-build.log" || status=$?
  if (( status != 0 )); then
    grep -E 'error CS[0-9]+|Build (Failed|Cancelled)|Exception' "${logs}/screenshot-build.log" | sort -u | head -20 >&2 || true
    echo "Linux build failed (exit ${status}); log: ${logs}/screenshot-build.log" >&2
    exit 1
  fi
fi
[[ -x "${player}" ]] || { echo "No player at ${player}; run without --no-build." >&2; exit 1; }

out="${screenshots}/$(date +%Y%m%d-%H%M%S)"
mkdir -p "${out}"
width="${size%x*}"; height="${size#*x}"
args=(-screenshot-out "${out}" -screenshot-frames "${frames}")
[[ -n "${scene}" ]] && args+=(-screenshot-scene "${scene}")

status=0
timeout 300 xvfb-run -a -s "-screen 0 ${width}x${height}x24" \
  "${player}" -force-glcore -screen-fullscreen 0 -screen-width "${width}" -screen-height "${height}" \
  -logFile "${logs}/player.log" "${args[@]}" "${extra[@]}" >/dev/null 2>&1 || status=$?

shopt -s nullglob
shots=("${out}"/*.png)
if (( status != 0 || ${#shots[@]} == 0 )); then
  grep -E 'Exception|Error' "${logs}/player.log" | head -20 >&2 || true
  echo "Player exited ${status} with ${#shots[@]} screenshot(s); log: ${logs}/player.log" >&2
  exit 1
fi
printf '%s\n' "${shots[@]}"
