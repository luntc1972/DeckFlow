#!/usr/bin/env bash
# Headless TEST launcher for DeckFlow.Studio.
#
# RULE: UI testing must NEVER open a browser on Windows.
# For operator use, launch the packaged Studio exe on port 5271.
set -euo pipefail

cd "$(dirname "$0")/.."

export DECKFLOW_DISABLE_AUTO_BROWSER=true
export ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-Development}"

# Why: port 5271 is the operator's packaged Studio.
STUDIO_PORT="${STUDIO_PORT-5281}"
if ! [[ "$STUDIO_PORT" =~ ^0*([0-9]{1,5})$ ]] ||
  (( 10#${BASH_REMATCH[1]} < 1 || 10#${BASH_REMATCH[1]} > 65535 )); then
  echo "error: STUDIO_PORT must be an integer in 1-65535" >&2
  exit 2
fi
STUDIO_PORT=$((10#${BASH_REMATCH[1]}))

# Why: Studio's appsettings.json pins a Kestrel endpoint, overriding --urls and ASPNETCORE_URLS.
export Kestrel__Endpoints__Http__Url="http://localhost:${STUDIO_PORT}"

# Why: reusing a server serves stale code, and the holder may be the operator's Studio.
port_in_use() {
  if command -v timeout >/dev/null 2>&1; then
    # Why: single quotes are intentional; the inner bash expands $1, so the port is passed as an argument, not spliced into the command.
    # shellcheck disable=SC2016
    timeout 2 bash -c ': >"/dev/tcp/127.0.0.1/$1"' _ "$STUDIO_PORT"
  else
    ( : >"/dev/tcp/127.0.0.1/${STUDIO_PORT}" )
  fi
}

if port_in_use 2>/dev/null; then
  echo "error: port ${STUDIO_PORT} is already in use; set STUDIO_PORT to a free port" >&2
  exit 1
fi

# The Workbench run root must be on NTFS, outside every Git worktree, and match launch.sh.
if [[ -z "${STUDIO_DATA_DIR:-}" ]]; then
  if command -v cmd.exe >/dev/null && command -v wslpath >/dev/null &&
    LOCAL_APP_DATA="$(cmd.exe /d /c 'echo %LOCALAPPDATA%' | tr -d '\r')" &&
    [[ -n "$LOCAL_APP_DATA" && "$LOCAL_APP_DATA" != "%LOCALAPPDATA%" ]] && LOCAL_APP_DATA="$(wslpath -u "$LOCAL_APP_DATA")"; then
    STUDIO_DATA_DIR="$LOCAL_APP_DATA/DeckFlow"
  else
    # Linux-hosted Studio is unsupported for Workbench. The setup panel reports that.
    STUDIO_DATA_DIR="${XDG_DATA_HOME:-$HOME/.local/share}/DeckFlow"
  fi
fi
mkdir -p -- "$STUDIO_DATA_DIR"
STUDIO_DATA_DIR="$(realpath -- "$STUDIO_DATA_DIR")"
export MTG_DATA_DIR="$STUDIO_DATA_DIR"

directory="$MTG_DATA_DIR"
while true; do
  if [[ -f "$directory/.git" || -d "$directory/.git" ]]; then
    echo "warning: the agent CLI rejects a run root inside a Git worktree" >&2
    break
  fi
  [[ "$directory" == / ]] && break
  directory="$(dirname -- "$directory")"
done

# WSL exposes the Windows SDK as dotnet.exe; native Linux has dotnet. Prefer
# whichever is on PATH so the same script runs from WSL or Linux.
DOTNET="$(command -v dotnet 2>/dev/null || command -v dotnet.exe 2>/dev/null || true)"
if [ -z "$DOTNET" ]; then
  echo "error: neither 'dotnet' nor 'dotnet.exe' found on PATH" >&2
  exit 1
fi

"$DOTNET" build DeckFlow.CLI/DeckFlow.CLI.csproj -nologo -v:q
CLI_EXE="$PWD/DeckFlow.CLI/bin/Debug/net10.0/DeckFlow.CLI.exe"
if [[ ! -f "$CLI_EXE" ]]; then
  CLI_EXE="$PWD/DeckFlow.CLI/bin/Debug/net10.0/DeckFlow.CLI"
fi
if [[ ! -f "$CLI_EXE" ]]; then
  echo "error: DeckFlow.CLI apphost not found in DeckFlow.CLI/bin/Debug/net10.0 after build" >&2
  exit 1
fi
export AgentWorkbench__CliPath="$CLI_EXE"

# Why: resolve symlinks so WSLENV is set even when dotnet points to dotnet.exe.
# The /p flag translates MTG_DATA_DIR and AgentWorkbench__CliPath to Windows paths.
DOTNET_REAL="$(readlink -f "$DOTNET" 2>/dev/null || echo "$DOTNET")"
if [[ "$DOTNET_REAL" == *.exe || "$DOTNET_REAL" == *"/mnt/c/"* ]]; then
  export WSLENV="${WSLENV:+${WSLENV}:}DECKFLOW_DISABLE_AUTO_BROWSER:ASPNETCORE_ENVIRONMENT:Kestrel__Endpoints__Http__Url:MTG_DATA_DIR/p:AgentWorkbench__CliPath/p:AgentWorkbench__ApiKeyFile:AgentWorkbench__AgentPrivateDir:AgentWorkbench__CheckoutPath"
fi

echo "DeckFlow.Studio (headless test mode) -> http://localhost:${STUDIO_PORT}"
echo "Data dir: ${MTG_DATA_DIR}"
echo "Agent CLI: ${AgentWorkbench__CliPath}"
echo "Auto-browser: DISABLED (DECKFLOW_DISABLE_AUTO_BROWSER=true). No Windows browser will open."

exec "$DOTNET" run --project DeckFlow.Studio --no-launch-profile
