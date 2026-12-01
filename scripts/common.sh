# Sourced by the other scripts. Sets ${root} (the project root), the Unity binary and the log paths.
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

# The Editor version the project pins, e.g. 6000.3.21f1.
unity_version="$(sed -n 's/^m_EditorVersion: //p' "${root}/ProjectSettings/ProjectVersion.txt")"
[[ -n "${unity_version}" ]] || { echo "Could not read the Editor version from ProjectVersion.txt." >&2; exit 1; }

# Override with UNITY_EDITOR if the Hub installs editors somewhere else.
if [[ "$(uname -s)" == Darwin ]]; then
  unity_bin="${UNITY_EDITOR:-/Applications/Unity/Hub/Editor/${unity_version}/Unity.app/Contents/MacOS/Unity}"
else
  unity_bin="${UNITY_EDITOR:-${HOME}/Unity/Hub/Editor/${unity_version}/Editor/Unity}"
fi
[[ -x "${unity_bin}" ]] || { echo "Unity ${unity_version} not found at ${unity_bin} (set UNITY_EDITOR)." >&2; exit 1; }

# Logs and outputs live in local/ (git-ignored; Syncthing syncs it except local/build and local/web).
logs="${root}/local/logs"
build_dir="${root}/local/build"
screenshots="${root}/local/screenshots"
mkdir -p "${logs}" "${build_dir}" "${screenshots}"

# Fails when another Unity process (a batch job or an open Editor on this machine) has the project open.
require_unlocked() {
  local lock="${root}/Temp/UnityLockfile"
  if [[ -f "${lock}" ]] && command -v fuser >/dev/null && fuser "${lock}" >/dev/null 2>&1; then
    echo "The project is open in another Unity process on this machine (Temp/UnityLockfile). Run one job at a time." >&2
    exit 1
  fi
}

# Lists Syncthing conflict copies, if any; returns 1 when there are some.
list_sync_conflicts() {
  local found
  found="$(find "${root}" \( -name Library -o -name Temp -o -name .git -o -name build \) -prune -o \
    -name '*.sync-conflict-*' -print)"
  [[ -z "${found}" ]] && return 0
  echo "Syncthing conflict copies (resolve them: keep one version, delete the other):" >&2
  echo "${found}" | sed "s|^${root}/|  |" >&2
  return 1
}
