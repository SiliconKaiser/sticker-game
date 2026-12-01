#!/usr/bin/env bash
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
hook_dir="${root}/.git/hooks"
mkdir -p "${hook_dir}"
cat >"${hook_dir}/pre-commit" <<'HOOK'
#!/bin/sh
exec "$(git rev-parse --show-toplevel)/scripts/pre-commit-build-number.sh"
HOOK
chmod +x "${hook_dir}/pre-commit" "${root}/scripts/pre-commit-build-number.sh"
echo "Installed ${hook_dir}/pre-commit"
