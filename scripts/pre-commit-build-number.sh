#!/usr/bin/env bash
set -euo pipefail

# Auto-increments Assets/_Project/Resources/BuildNumber.txt when it is unchanged vs HEAD.
# Manual edits of that file fail the commit unless ALLOW_MANUAL_BUILD_NUMBER=1 (commit the working copy, no bump).

root="$(git rev-parse --show-toplevel)"
file="Assets/_Project/Resources/BuildNumber.txt"
path="${root}/${file}"

if [[ -f "${root}/.git/MERGE_HEAD" ]] || [[ -d "${root}/.git/rebase-merge" ]] || [[ -d "${root}/.git/rebase-apply" ]]; then
  exit 0
fi

read_number() {
  local text
  text="$(tr -d '[:space:]' <"$path")"
  [[ "${text}" =~ ^[0-9]+$ ]] || { echo "Build number in ${file} must be a non-negative integer, got: ${text}" >&2; exit 1; }
  echo "${text}"
}

[[ -f "${path}" ]] || { echo "Missing ${file}" >&2; exit 1; }

if ! git cat-file -e "HEAD:${file}" 2>/dev/null; then
  read_number >/dev/null
  git add -- "${path}"
  exit 0
fi

changed=0
if ! git diff --quiet HEAD -- "${file}" || ! git diff --quiet --cached HEAD -- "${file}"; then
  changed=1
fi

if [[ -n "${ALLOW_MANUAL_BUILD_NUMBER:-}" ]]; then
  (( changed )) && read_number >/dev/null
  exit 0
fi

if (( changed )); then
  echo "${file} was edited by hand. The pre-commit hook maintains this counter." >&2
  echo "To commit this number as-is (no bump): ALLOW_MANUAL_BUILD_NUMBER=1 git commit ..." >&2
  exit 1
fi

current="$(read_number)"
next=$((current + 1))
printf '%s\n' "${next}" >"${path}"
git add -- "${path}"
echo "Build number ${current} -> ${next}"
