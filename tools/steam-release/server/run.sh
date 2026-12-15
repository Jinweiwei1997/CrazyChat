#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
# Alibaba Cloud Linux 3 ships Python 3.6 — use stdlib server (no pip).
exec python3 stdlib_server.py
