#!/usr/bin/env bash
# EsCode AI IDE - macOS / Linux launcher (counterpart of Start-EsCode.ps1).
# Builds what is missing on first run, starts the backend, opens the Electron window and
# stops the backend it started when the window is closed.
#
# Optional environment variables:
#   ESCODE_API_URL       backend address (default http://127.0.0.1:5188)
#   ESCODE_ELECTRON_BIN  Electron executable to use instead of desktop/node_modules/.bin/electron
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
BACKEND_DIR="$ROOT/backend"
API_DIR="$BACKEND_DIR/EsCode.Api"
API_DLL="$API_DIR/bin/Debug/net10.0/EsCode.Api.dll"
DESKTOP_DIR="$ROOT/desktop"
API_URL="${ESCODE_API_URL:-http://127.0.0.1:5188}"
# The backend log goes into a directory only this user can write to, never a shared temp directory.
if [ "$(uname -s)" = "Darwin" ]; then
  LOG_DIR="$HOME/Library/Logs/EsCode"
else
  LOG_DIR="${XDG_STATE_HOME:-$HOME/.local/state}/escode"
fi
LOG_FILE="$LOG_DIR/api.log"
BACKEND_PID=""

fail() {
  echo "[ERROR] $*" >&2
  exit 1
}

# 0. Prerequisites. A user-local SDK installed with dotnet-install.sh lives in ~/.dotnet.
if ! command -v dotnet >/dev/null 2>&1 && [ -x "$HOME/.dotnet/dotnet" ]; then
  export DOTNET_ROOT="$HOME/.dotnet"
  export PATH="$HOME/.dotnet:$PATH"
fi
command -v dotnet >/dev/null 2>&1 || fail ".NET 10 SDK not found. Install it from https://dotnet.microsoft.com/download"
command -v node >/dev/null 2>&1 || fail "Node.js not found. Install Node.js 20+ from https://nodejs.org/"
command -v npm >/dev/null 2>&1 || fail "npm not found. Install Node.js 20+ from https://nodejs.org/"
command -v curl >/dev/null 2>&1 || fail "curl not found. Install curl and run this script again."

backend_up() {
  curl -fs -m 2 "$API_URL/api/health" >/dev/null 2>&1
}

# Per-launch API session token shared by the backend and the desktop app (the API rejects requests
# without it). It travels only through the environment: never on a command line, never printed.
if [ -z "${ESCODE_API_TOKEN:-}" ]; then
  ESCODE_API_TOKEN="$(od -An -N32 -tx1 /dev/urandom | tr -d ' \n')"
fi
export ESCODE_API_TOKEN

# True when the backend that is already running holds our token. The token itself is never sent: the backend
# answers a random challenge with HMAC-SHA256(SHA-256(token), "challenge:port") (see ApiSessionToken.ProofFor),
# so a foreign program listening on the port learns nothing.
backend_accepts_token() {
  command -v openssl >/dev/null 2>&1 || fail "openssl not found; it is needed to verify the running backend."
  local challenge port key expected body
  challenge="$(od -An -N32 -tx1 /dev/urandom | tr -d ' \n')"
  port="${API_URL##*:}"
  port="${port%%/*}"
  key="$(printf '%s' "$ESCODE_API_TOKEN" | openssl dgst -sha256 -r | cut -d' ' -f1)"
  expected="$(printf '%s:%s' "$challenge" "$port" | openssl dgst -sha256 -mac HMAC -macopt "hexkey:$key" -r | cut -d' ' -f1)"
  body="$(curl -fs -m 2 "$API_URL/api/health?challenge=$challenge" 2>/dev/null)" || return 1
  printf '%s' "$body" | grep -q "\"proof\":[[:space:]]*\"$expected\""
}

# Stops the backend only if this script started it; a backend that was already running is left alone.
cleanup() {
  if [ -n "$BACKEND_PID" ] && kill -0 "$BACKEND_PID" 2>/dev/null; then
    echo "Stopping EsCode.Api (pid $BACKEND_PID)..."
    kill "$BACKEND_PID" 2>/dev/null || true
    wait "$BACKEND_PID" 2>/dev/null || true
  fi
}
trap cleanup EXIT
trap 'exit 130' INT TERM

# 1. Build the .NET backend on first run
if [ ! -f "$API_DLL" ]; then
  echo "[Setup 1/3] Building .NET 10 backend (first run)..."
  dotnet build "$BACKEND_DIR/EsCode.sln" --nologo || fail "Backend build failed."
fi

# 2. Install desktop dependencies on first run
if [ ! -d "$DESKTOP_DIR/node_modules" ]; then
  echo "[Setup 2/3] Installing desktop dependencies (npm install)..."
  (cd "$DESKTOP_DIR" && npm install) || fail "npm install failed."
fi

# 3. Build the desktop bundle on first run
if [ ! -f "$DESKTOP_DIR/dist/index.html" ]; then
  echo "[Setup 3/3] Building desktop UI bundle (npm run build)..."
  (cd "$DESKTOP_DIR" && npm run build) || fail "Desktop build failed."
fi

if backend_up; then
  backend_accepts_token || fail "A backend is already running on $API_URL with a different session token. Stop it (or start this script with the same ESCODE_API_TOKEN) and try again."
  echo "[1/2] EsCode.Api is already running on $API_URL; reusing it."
else
  echo "[1/2] Starting EsCode.Api on $API_URL (log: $LOG_FILE)..."
  mkdir -p "$LOG_DIR"
  chmod 700 "$LOG_DIR"
  (cd "$API_DIR" && exec dotnet "$API_DLL" --urls "$API_URL") >"$LOG_FILE" 2>&1 &
  BACKEND_PID=$!
  for _ in $(seq 1 75); do
    backend_up && break
    kill -0 "$BACKEND_PID" 2>/dev/null || fail "Backend exited early. See $LOG_FILE"
    sleep 0.4
  done
  backend_up || fail "Backend did not become healthy within 30 seconds. See $LOG_FILE"
fi

echo "[2/2] Launching EsCode Electron desktop IDE..."
ELECTRON_BIN="${ESCODE_ELECTRON_BIN:-$DESKTOP_DIR/node_modules/.bin/electron}"
[ -x "$ELECTRON_BIN" ] || fail "Electron not found at $ELECTRON_BIN. Delete desktop/node_modules and run this script again."
cd "$DESKTOP_DIR"
# Not exec'd: the script has to outlive the window so the EXIT trap can stop the backend.
ESCODE_USE_DIST=1 ESCODE_API_URL="$API_URL" "$ELECTRON_BIN" .
