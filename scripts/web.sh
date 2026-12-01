#!/usr/bin/env bash
# Hosts this project's WebGL build, independently of every other project: its own Caddy (systemd user service
# game-<project>-web) on its own port, serving local/web/current at http://<this machine>:<port>/ on every network
# interface, so it is reachable on the LAN and over a VPN such as Tailscale alike.
#
# Usage: web.sh install     one time: pick a free port and start the service
#        web.sh publish     copy local/build/webgl into a new release and make it current
#        web.sh list        list releases, marking the current one
#        web.sh rollback    make the previous release current
#        web.sh status      service, port, URL
#        web.sh uninstall   stop and remove the service (keeps local/web)
set -euo pipefail
source "$(dirname "$0")/common.sh"
source "$(dirname "$0")/webgl-player.sh"

project="$(basename "${root}")"
service="game-${project}-web"
unit="${HOME}/.config/systemd/user/${service}.service"
web_root="${root}/local/web"
releases="${web_root}/releases"
current="${web_root}/current"
keep=5
caddy_bin="${CADDY_BIN:-$(command -v caddy || echo "${HOME}/.local/bin/caddy")}"

port() { sed -n 's/^Environment=WEB_PORT=//p' "${unit}" 2>/dev/null || true; }

url() { echo "http://$(hostname):$(port)/"; }

# First port from 8100 that no other game-*-web service has claimed and nothing listens on.
free_port() {
  local p taken
  taken="$(sed -n 's/^Environment=WEB_PORT=//p' "${HOME}"/.config/systemd/user/game-*-web.service 2>/dev/null || true)"
  for p in $(seq 8100 8199); do
    grep -qx "${p}" <<<"${taken}" && continue
    ss -ltnH "sport = :${p}" | grep -q . && continue
    echo "${p}"; return 0
  done
  echo "No free port in 8100-8199." >&2; return 1
}

switch_to() {
  ln -sfn "releases/$1" "${current}.tmp"
  mv -T "${current}.tmp" "${current}"
  echo "Current: $1"
}

current_name() { [[ -L "${current}" ]] && basename "$(readlink "${current}")"; }

case "${1:-}" in
  install)
    [[ -x "${caddy_bin}" ]] || { echo "Caddy not found (set CADDY_BIN)." >&2; exit 1; }
    p="$(port)"; [[ -n "${p}" ]] || p="$(free_port)"
    mkdir -p "${releases}" "$(dirname "${unit}")"
    WEB_ROOT="${web_root}" WEB_PORT="${p}" "${caddy_bin}" validate --config "${root}/scripts/Caddyfile" \
      --adapter caddyfile >/dev/null 2>&1 || { echo "Invalid scripts/Caddyfile:" >&2; WEB_ROOT="${web_root}" WEB_PORT="${p}" "${caddy_bin}" validate --config "${root}/scripts/Caddyfile" --adapter caddyfile; exit 1; }
    cat >"${unit}" <<UNIT
[Unit]
Description=${project} WebGL build (${web_root}/current) on port ${p}
After=network-online.target

[Service]
Environment=WEB_ROOT=${web_root}
Environment=WEB_PORT=${p}
ExecStart=${caddy_bin} run --config ${root}/scripts/Caddyfile --adapter caddyfile
Restart=on-failure
RestartSec=5

[Install]
WantedBy=default.target
UNIT
    systemctl --user daemon-reload
    systemctl --user enable --now "${service}" >/dev/null 2>&1
    systemctl --user restart "${service}"
    echo "Service ${service} on port ${p}"
    [[ "$(loginctl show-user "$(id -un)" -p Linger --value 2>/dev/null)" == yes ]] \
      || echo "Lingering is off: sudo loginctl enable-linger $(id -un)  (keeps the service up after logout)"
    echo "URL: $(url)"
    ;;
  publish)
    [[ -f "${unit}" ]] || { echo "Not installed: run scripts/web.sh install first." >&2; exit 1; }
    src="${build_dir}/webgl"
    webgl_player_complete "${src}" || { echo "${src} is missing or incomplete; run scripts/build-webgl.sh." >&2; exit 1; }
    build_number="$(tr -d '[:space:]' <"${root}/Assets/_Project/Resources/BuildNumber.txt")"
    name="$(date +%Y%m%d-%H%M%S)-build${build_number}-$(git -C "${root}" rev-parse --short HEAD 2>/dev/null || echo nogit)"
    [[ -z "$(git -C "${root}" status --porcelain 2>/dev/null)" ]] || name="${name}-dirty"
    mkdir -p "${releases}"
    cp -a "${src}" "${releases}/${name}.tmp"
    mv -T "${releases}/${name}.tmp" "${releases}/${name}"
    switch_to "${name}"
    ls -1 "${releases}" | sort | head -n "-${keep}" | while IFS= read -r old; do
      [[ "${old}" == "$(current_name)" ]] || rm -rf "${releases:?}/${old}"
    done
    echo "Play: $(url)"
    ;;
  list)
    cur="$(current_name || true)"
    for r in $(ls -1 "${releases}" 2>/dev/null | sort); do
      [[ "${r}" == "${cur}" ]] && echo "* ${r}" || echo "  ${r}"
    done
    ;;
  rollback)
    cur="$(current_name)" || { echo "Nothing is published." >&2; exit 1; }
    prev="$(ls -1 "${releases}" | sort | grep -B1 -x "${cur}" | head -n1)"
    [[ -n "${prev}" && "${prev}" != "${cur}" ]] || { echo "No release older than ${cur}." >&2; exit 1; }
    switch_to "${prev}"
    ;;
  status)
    [[ -f "${unit}" ]] || { echo "Not installed (scripts/web.sh install)."; exit 0; }
    echo "Service: ${service} ($(systemctl --user is-active "${service}")), port $(port)"
    echo "Current: $(current_name || echo none)"
    echo "URL:     $(url)"
    ;;
  uninstall)
    systemctl --user disable --now "${service}" >/dev/null 2>&1 || true
    rm -f "${unit}"
    systemctl --user daemon-reload
    echo "Removed ${service}. Releases stay in ${web_root}."
    ;;
  *)
    sed -n '2,12p' "$0" | sed 's/^# \{0,1\}//' >&2
    exit 2
    ;;
esac
