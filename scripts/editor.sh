#!/usr/bin/env bash
# One-shot headless Unity jobs: each opens the project, does its work and exits. No Editor stays running.
# Usage: editor.sh compile | test [EditMode|PlayMode] | log [lines] | batch <unity args...>
set -euo pipefail
source "$(dirname "$0")/common.sh"

batch_log="${logs}/batch.log"

run_unity() {
  require_unlocked
  "${unity_bin}" -batchmode -nographics -projectPath "${root}" -logFile "${batch_log}" "$@"
}

case "${1:-}" in
  compile)
    # Also imports new and changed files, so Unity writes their .meta files.
    status=0
    run_unity -quit || status=$?
    if (( status != 0 )); then
      grep -E 'error CS[0-9]+' "${batch_log}" | sort -u >&2 || true
      echo "Compile failed (exit ${status}); full log: ${batch_log}" >&2
      list_sync_conflicts || true
      exit "${status}"
    fi
    grep -E 'warning CS[0-9]+' "${batch_log}" | sort -u | head -20 || true
    echo "Compiled."
    list_sync_conflicts || exit 3
    ;;
  test)
    platform="${2:-EditMode}"
    results="${logs}/test-results.xml"
    rm -f "${results}"
    status=0
    # -runTests quits by itself; -quit would end the run before the tests.
    run_unity -runTests -testPlatform "${platform}" -testResults "${results}" || status=$?
    [[ -f "${results}" ]] || { echo "No test results (exit ${status}); see ${batch_log}" >&2; exit 1; }
    grep -o '<test-run[^>]*' "${results}" | grep -oE '(result|total|passed|failed)="[^"]*"' | tr '\n' ' '
    echo
    grep -oE '<test-case [^>]*fullname="[^"]*"[^>]*result="Failed"' "${results}" \
      | grep -oE 'fullname="[^"]*"' >&2 || true
    echo "Results: ${results}"
    exit "${status}"
    ;;
  log)
    tail -n "${2:-50}" "${batch_log}"
    ;;
  batch)
    shift
    require_unlocked
    "${unity_bin}" -batchmode -nographics -projectPath "${root}" "$@"
    ;;
  *)
    echo "Usage: $0 compile | test [EditMode|PlayMode] | log [lines] | batch <unity args...>" >&2
    exit 2
    ;;
esac
