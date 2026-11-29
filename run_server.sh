#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

exec python3 "$SCRIPT_DIR/server/openquest_server.py" \
    --host 0.0.0.0 \
    --port 9001 \
    --preview-port 9002 \
    --output "$SCRIPT_DIR/server/received_recordings" \
    --extract \
    "$@"
