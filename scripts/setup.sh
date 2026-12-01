#!/usr/bin/env bash
# One-time setup of this project on the Linux server (safe to re-run): CLAUDE.local.md, local/ folders, git and its
# hook, the first import (Unity writes every .meta file), tests, a first commit, and web hosting.
# Run it after new-project.sh, and after cloning the project onto another server.
set -euo pipefail
source "$(dirname "$0")/common.sh"
cd "${root}"

[[ -f CLAUDE.local.md ]] || { cp CLAUDE.local.md.example CLAUDE.local.md; echo "Created CLAUDE.local.md."; }
mkdir -p local/inbox local/logs local/screenshots local/build notes/scrap

[[ -d .git ]] || { git init -q -b main; echo "Initialized git."; }
scripts/install-git-hooks.sh >/dev/null

echo "Importing and compiling (the first import takes a few minutes)..."
scripts/editor.sh compile

if ! git rev-parse -q --verify HEAD >/dev/null; then
  git add -A
  git commit -q -m "Create $(basename "${root}") from the game-dev template"
  echo "First commit: $(git log --oneline | head -n1)"
fi

echo "Setting up web hosting..."
scripts/web.sh install || echo "Web hosting isn't set up; fix the above and run scripts/web.sh install." >&2
