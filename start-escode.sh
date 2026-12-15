#!/usr/bin/env bash
# EsCode AI IDE - macOS / Linux launcher (counterpart of Start-EsCode.ps1).
# Builds what is missing on first run, starts the backend, opens the Electron window and
# stops the backend it started when the window is closed.
#
#   ./start-escode.sh                normal start
#   ./start-escode.sh --smoke-test   check without a window: build the backend if needed, start it with a new token
#                                    and a throw-away data folder, verify its token proof, call the API
#                                    (desktop/scripts/smoke-api.mjs), stop it and check that no backend process is
#                                    left. Exit 0 = OK.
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
SMOKE_TEST=0

fail() {
  echo "[ERROR] $*" >&2
  exit 1
}

for arg in "$@"; do
  case "$arg" in
    --smoke-test) SMOKE_TEST=1 ;;
    *) fail "Unknown argument: $arg (supported: --smoke-test)" ;;
  esac
done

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

# True when $1 is missing or a file below $2 (find expression in the rest) is newer, e.g. after `git pull`.
# Build output, dependencies, hidden folders and the test projects are not sources of the app.
out_of_date() {
  local target="$1" dir="$2"
  shift 2
  [ -e "$target" ] || return 0
  [ -n "$(find "$dir" \( -name bin -o -name obj -o -name node_modules -o -name dist -o -name release \
    -o -name build -o -name '.?*' -o -name 'EsCode.Tests*' -o -name EsCode.Benchmarks \) -prune -o \
    -type f \( "$@" \) -newer "$target" -print 2>/dev/null | head -n 1)" ]
}

# 1. Build the .NET backend on first run and whenever its sources changed
if out_of_date "$API_DLL" "$BACKEND_DIR" -name '*.cs' -o -name '*.csproj' -o -name '*.props' -o -name '*.targets' \
  -o -name 'appsettings*.json'; then
  echo "[Setup 1/3] Building .NET 10 backend..."
  dotnet build "$BACKEND_DIR/EsCode.sln" --nologo || fail "Backend build failed."
fi

# Every process below pid $1 (by parent pid).
descendants() {
  local child
  for child in $(pgrep -P "$1" 2>/dev/null || true); do
    echo "$child"
    descendants "$child"
  done
}

smoke_test() {
  local port smoke_root data_dir work_dir children left pid
  port="$(node -e "const s=require('net').createServer().listen(0,'127.0.0.1',()=>{console.log(s.address().port);s.close()})")"
  API_URL="http://127.0.0.1:$port"
  # Own port, own token, own data folder (a name with spaces and Turkish characters).
  ESCODE_API_TOKEN="$(od -An -N32 -tx1 /dev/urandom | tr -d ' \n')"
  export ESCODE_API_TOKEN
  local tmp="${TMPDIR:-/tmp}"
  smoke_root="$(mktemp -d "${tmp%/}/escode smoke ğüşİ.XXXXXX")"
  data_dir="$smoke_root/data"
  work_dir="$smoke_root/work"
  mkdir -p "$data_dir" "$work_dir"
  echo "[Smoke] bash $BASH_VERSION; backend on $API_URL; data in $data_dir"

  (cd "$API_DIR" && ESCODE_DATA_DIR="$data_dir" ESCODE_PARENT_PID="$$" exec dotnet "$API_DLL" --urls "$API_URL") \
    >"$smoke_root/api.log" 2>&1 &
  BACKEND_PID=$!
  local status=0
  {
    for _ in $(seq 1 225); do
      backend_up && break
      kill -0 "$BACKEND_PID" 2>/dev/null || break
      sleep 0.4
    done
    backend_up || { echo "[Smoke] the backend did not answer /api/health within 90 s" >&2; status=1; }
    [ "$status" -ne 0 ] || backend_accepts_token || { echo "[Smoke] no valid token proof" >&2; status=1; }
    [ "$status" -ne 0 ] || echo "  ok  token proof (HMAC-SHA256)"
    [ "$status" -ne 0 ] || ESCODE_API_URL="$API_URL" node "$DESKTOP_DIR/scripts/smoke-api.mjs" --work-dir "$work_dir" || status=1
    if [ "$status" -eq 0 ] && [ -z "$(ls -A "$data_dir")" ]; then
      echo "[Smoke] the backend wrote nothing to ESCODE_DATA_DIR" >&2
      status=1
    fi
    [ "$status" -ne 0 ] || echo "  ok  data written to the isolated ESCODE_DATA_DIR"
  }

  children="$(descendants "$BACKEND_PID")"
  kill "$BACKEND_PID" 2>/dev/null || true
  wait "$BACKEND_PID" 2>/dev/null || true
  sleep 0.5
  left=""
  for pid in $BACKEND_PID $children; do
    if kill -0 "$pid" 2>/dev/null; then left="$left $pid"; fi
  done
  BACKEND_PID=""
  if [ "$status" -eq 0 ]; then
    if [ -n "$left" ]; then
      echo "[Smoke] processes left after stopping the backend:$left" >&2
      status=1
    elif backend_up; then
      echo "[Smoke] something still answers on $API_URL after the backend was stopped" >&2
      status=1
    else
      echo "  ok  backend stopped, no process left ($(echo "$children" | grep -c . || true) child process(es) checked)"
    fi
  fi
  if [ "$status" -ne 0 ]; then
    echo "----- backend log -----" >&2
    tail -n 60 "$smoke_root/api.log" >&2 || true
  fi
  rm -rf "$smoke_root"
  [ "$status" -eq 0 ] || fail "Smoke test failed."
  echo "[Smoke] OK"
  exit 0
}

[ "$SMOKE_TEST" -eq 0 ] || smoke_test

# 2. Install desktop dependencies on first run and whenever package-lock.json changed
if [ ! -d "$DESKTOP_DIR/node_modules" ] || [ "$DESKTOP_DIR/package-lock.json" -nt "$DESKTOP_DIR/node_modules/.package-lock.json" ]; then
  echo "[Setup 2/3] Installing desktop dependencies (npm install)..."
  (cd "$DESKTOP_DIR" && npm install) || fail "npm install failed."
fi

# 3. Build the desktop bundle on first run and whenever its sources changed
DIST_INDEX="$DESKTOP_DIR/dist/index.html"
if out_of_date "$DIST_INDEX" "$DESKTOP_DIR/src" -name '*' ||
  [ -n "$(find "$DESKTOP_DIR" -maxdepth 1 -type f \( -name index.html -o -name package.json -o -name vite.config.ts \
    -o -name tsconfig.json -o -name csp.mjs \) -newer "$DIST_INDEX" -print 2>/dev/null)" ]; then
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
