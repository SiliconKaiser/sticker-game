#!/usr/bin/env bash
# Lists Syncthing conflict copies in the project; exits 1 if there are any.
set -euo pipefail
source "$(dirname "$0")/common.sh"
list_sync_conflicts && echo "No sync conflicts."
