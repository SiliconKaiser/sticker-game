#!/usr/bin/env bash
# Uploads the WebGL build (local/build/webgl, from build-webgl.sh) to the project's itch.io page, html5 channel, and
# waits until itch.io has processed it. This publishes to players: run it only when Fabian asks for that upload.
#
#   scripts/itch-push.sh             upload
#   scripts/itch-push.sh --dry-run   check what would be uploaded, upload nothing
#
# The page (user/game) is in scripts/itch-page.txt. butler reads the API key from BUTLER_API_KEY in the environment
# (~/.secrets); it is never written anywhere or passed on a command line.
set -euo pipefail
source "$(dirname "$0")/common.sh"
source "$(dirname "$0")/webgl-player.sh"

dry_run=()
case "${1:-}" in
  "") ;;
  --dry-run) dry_run=(--dry-run) ;;
  *) echo "Usage: $0 [--dry-run]" >&2; exit 2 ;;
esac

command -v butler >/dev/null || { echo "butler is not installed (see ~/game-dev/CLAUDE.md)." >&2; exit 1; }
[[ -n "${BUTLER_API_KEY:-}" ]] || { echo "BUTLER_API_KEY is not set: add it to ~/.secrets." >&2; exit 1; }
page_file="${root}/scripts/itch-page.txt"
[[ -f "${page_file}" ]] || { echo "No ${page_file}: put the page's user/game name in it." >&2; exit 1; }
page="$(tr -d '[:space:]' <"${page_file}")"
[[ "${page}" =~ ^[A-Za-z0-9_-]+/[A-Za-z0-9_-]+$ ]] || { echo "${page_file} should hold user/game, not '${page}'." >&2; exit 1; }

src="${build_dir}/webgl"
webgl_player_complete "${src}" || { echo "${src} is missing or incomplete; run scripts/build-webgl.sh." >&2; exit 1; }
# The upload's version is the build number the build was made at (build-webgl.sh records it), from a committed tree.
[[ -f "${src}.version" ]] || { echo "No ${src}.version: rebuild with scripts/build-webgl.sh." >&2; exit 1; }
read -r version commit options <"${src}.version"
[[ "${commit}" != *-dirty ]] \
  || { echo "Build ${version} was made with uncommitted changes: commit, rebuild, then upload." >&2; exit 1; }
[[ "${options:-}" != *fullscreen-toggle* ]] \
  || { echo "Build ${version} keeps the in-game full-screen toggle, which clashes with itch.io's: rebuild without it." >&2; exit 1; }
echo "Build ${version} (commit ${commit}) → ${page}:html5${dry_run:+ (dry run)}"

butler push "${src}" "${page}:html5" --userversion "${version}" "${dry_run[@]}"
(( ${#dry_run[@]} == 0 )) || exit 0

echo "Waiting for itch.io to process build ${version}..."
for _ in $(seq 60); do
  line="$(butler status "${page}:html5" 2>&1 | grep '| html5' || true)"
  if [[ "${line}" =~ ✓.*\|[[:space:]]+${version}[[:space:]]+\| ]]; then
    echo "${line}"
    echo "Live: https://${page%%/*}.itch.io/${page#*/} (build ${version}, html5)"
    exit 0
  fi
  sleep 5
done
echo "Still processing after 5 minutes; check with: butler status ${page}:html5" >&2
exit 1
