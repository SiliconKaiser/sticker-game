# Sourced by build-webgl.sh and web.sh.

# macOS writes .DS_Store into any folder opened in Finder.
webgl_player_prune_junk() {
  find "$1" -name '.DS_Store' -delete
}

# True when index.html exists and every Build/ file it references (loader, data, framework, wasm) is present.
webgl_player_complete() {
  local dir="$1"
  local index="${dir}/index.html"
  [[ -f "${index}" && -d "${dir}/Build" ]] || return 1

  local names name count=0
  # Unity writes either "Build/<name>" or buildUrl + "/<name>" (Unity 6's default template).
  names="$(grep -oE '("Build/|buildUrl \+ "/)[^"]+"' "${index}" | sed -E 's#^("Build/|buildUrl \+ "/)##; s#"$##')"
  [[ -n "${names}" ]] || return 1
  while IFS= read -r name; do
    [[ -n "${name}" ]] || continue
    [[ -f "${dir}/Build/${name}" ]] || return 1
    count=$((count + 1))
  done <<< "${names}"
  (( count >= 4 ))
}
