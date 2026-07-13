#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

if ! command -v pwsh >/dev/null 2>&1; then
  echo "PowerShell 7 or later (pwsh) is required; this wrapper is not an independent Bash implementation." >&2
  exit 1
fi

pwsh -NoProfile -ExecutionPolicy Bypass -File ./scripts/reproduce-season7.ps1
