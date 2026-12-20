#!/usr/bin/env bash
set -euo pipefail

fail() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }

(( $# <= 1 )) || fail 'Usage: publish-agent-cli-linux.sh [output-directory]'
output=${1-${XDG_DATA_HOME:-$HOME/.local/share}/deckflow/agent-cli/linux-x64}
[[ -n "$output" ]] || fail 'The output directory argument must not be empty.'
# Why: T4 checks the canonical path, including its physical ancestors.
output=$(realpath -m -- "$output")

# Why: An inherited CDPATH can redirect this cd and print to stdout.
CDPATH= cd -P -- "$(dirname -- "${BASH_SOURCE[0]}")/.."
project="$PWD/DeckFlow.CLI/DeckFlow.CLI.csproj"

# Why: A Windows executable on WSL can also be exposed as dotnet on PATH.
if sdk=$(type -P dotnet) && [[ -f "$sdk" && -x "$sdk" ]] &&
    [[ $(od -An -tx1 -N4 -- "$sdk") == ' 7f 45 4c 46' ]]; then
    node=node
elif command -v wslpath >/dev/null && sdk=$(type -P dotnet.exe); then
    node=node.exe
else
    fail 'No Linux dotnet or WSL Windows dotnet.exe found on PATH.'
fi

# Why: Publishing builds DeckFlow.Web and runs TypeScript through the SDK host's Node.
type -P "$node" >/dev/null || fail "$node is required on PATH to build DeckFlow.Web TypeScript."
[[ -d DeckFlow.Web/node_modules ]] || fail 'DeckFlow.Web/node_modules is required to build TypeScript.'

refuse_symlinks() {
    local link
    link=$(find "$output" -type l -print -quit)
    [[ -z "$link" ]] || fail "Symbolic link in the publish directory: $link"
}

check_ancestor_modes() {
    local directory="$output" mode
    while :; do
        mode=$(stat -c '%a' -- "$directory")
        (( (8#$mode & 8#022) == 0 )) || fail "Publish path directory is group- or other-writable: $directory"
        [[ "$directory" != / ]] || break
        directory=$(dirname -- "$directory")
    done
}

umask 022
created_dirs=()
if [[ -d "$output" ]]; then
    refuse_symlinks
    # Why: The runtime loads files from this directory, including stale files left by a previous publish.
    entry=$(find "$output" -mindepth 1 -print -quit)
    [[ -z "$entry" ]] || fail "Publish output directory must be empty: $output"
else
    directory="$output"
    while [[ ! -d "$directory" ]]; do
        created_dirs+=("$directory")
        directory=$(dirname -- "$directory")
    done
    for ((i = ${#created_dirs[@]} - 1; i >= 0; i--)); do
        mkdir -- "${created_dirs[i]}" || fail "Could not create directory: ${created_dirs[i]}"
    done
fi

check_ancestor_modes
sdk_output="$output"
if [[ "$node" == node.exe ]]; then
    project=$(wslpath -w "$project") || fail 'Could not convert the project path for dotnet.exe.'
    sdk_output=$(wslpath -w "$output") || fail 'Could not convert the output path for dotnet.exe.'
fi

"$sdk" publish "$project" -c Release -r linux-x64 --self-contained true -o "$sdk_output" >&2 ||
    fail "Publish failed with $sdk."

refuse_symlinks
binary="$output/DeckFlow.CLI"
[[ -f "$binary" ]] || fail "Published binary is missing: $binary"
foreign_entry=$(find "$output" ! -uid "$EUID" -print -quit)
[[ -z "$foreign_entry" ]] || fail "Publish output is not owned by the current user: $foreign_entry"

# Why: Windows dotnet.exe can create group- or other-writable files and directories on WSL.
find "$output" -mindepth 1 -perm /022 -exec chmod go-w -- {} +
if (( ${#created_dirs[@]} )); then
    chmod go-w -- "$output"
fi
chmod u+x -- "$binary"
[[ -x "$binary" ]] || fail "Published binary is not executable: $binary"

check_ancestor_modes
writable_entry=$(find "$output" -perm /022 -print -quit)
[[ -z "$writable_entry" ]] || fail "Publish output is group- or other-writable: $writable_entry"

printf '%s\n' "$binary"
