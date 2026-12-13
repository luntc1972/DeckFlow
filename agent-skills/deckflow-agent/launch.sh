#!/usr/bin/env bash
set -euo pipefail
umask 077

usage() {
    printf 'Usage: %s <runId> --private-dir <dir> [--dry-run]\n' "${0##*/}" >&2
    exit 2
}

fail() {
    printf '%s\n' "$1" >&2
    exit 2
}

contains_dir() {
    local parent=$1 candidate=$2
    while [[ $candidate != / ]]; do
        if [[ $candidate -ef $parent ]]; then
            return 0
        fi
        candidate=${candidate%/*}
        candidate=${candidate:-/}
    done
    [[ / -ef $parent ]]
}

run_id=
private_dir=
dry_run=false
while (( $# )); do
    case "$1" in
        --private-dir)
            [[ $# -ge 2 && -z $private_dir && -n $2 && $2 != --* ]] || usage
            private_dir=$2
            shift
            ;;
        --dry-run)
            dry_run=true
            ;;
        -*)
            usage
            ;;
        *)
            [[ -z $run_id ]] || usage
            run_id=$1
            ;;
    esac
    shift
done

guid_pattern='^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}$'
[[ $run_id =~ $guid_pattern && $run_id != 00000000-0000-0000-0000-000000000000 ]] ||
    fail 'runId must be a nonempty GUID in D format.'

skill_dir=$(cd -P -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
repo_root=$(cd -P -- "$skill_dir/../.." && pwd -P)
[[ -n $private_dir && -d $private_dir ]] || fail '--private-dir must name an existing directory.'
private_dir=$(cd -P -- "$private_dir" && pwd -P && printf '.')
private_dir=${private_dir%$'\n.'}
if contains_dir "$repo_root" "$private_dir" || contains_dir "$private_dir" "$repo_root"; then
    fail '--private-dir must be outside the repository and must not contain it.'
fi

case "$private_dir" in
    *'*'*|*'?'*|*'['*|*']'*|*'('*|*')'*|*'\'*|*$'\n'*|*$'\r'*)
        fail '--private-dir contains characters that cannot safely be embedded in permission rules.'
        ;;
esac

temp_parent=$(cd -P -- "${TMPDIR:-/tmp}" && pwd -P)
home_claude_dir=$(realpath -m -- "$HOME/.claude")
if contains_dir "$home_claude_dir" "$temp_parent" || contains_dir "$private_dir" "$temp_parent"; then
    fail 'TMPDIR must be outside the private directory and ~/.claude.'
fi

session_dir=$(mktemp -d "$temp_parent/deckflow-agent.XXXXXXXX")
settings_path=$session_dir/settings.json
prompt_path=$session_dir/system-prompt.md
export CLAUDE_CONFIG_DIR=$session_dir/claude
mkdir -- "$CLAUDE_CONFIG_DIR"

python3 - "$skill_dir/claude-settings.json" "$settings_path" "$private_dir" <<'PY'
import json
import sys
from pathlib import Path

template, output, private_dir = sys.argv[1:]
settings = json.loads(Path(template).read_text(encoding="utf-8"))
settings["permissions"]["deny"].extend([
    f"Read(/{private_dir}/**)",
    f"Bash(*{private_dir}*)",
])
Path(output).write_text(json.dumps(settings, indent=2) + "\n", encoding="utf-8")
PY

{
    printf 'Use the following local skill for this supervised DeckFlow session. The user supplied run ID %s.\n\n' "$run_id"
    sed '1,/^---$/d' "$skill_dir/SKILL.md"
} > "$prompt_path"

claude_args=(
    --settings "$settings_path"
    --permission-mode default
    --append-system-prompt-file "$prompt_path"
)
if $dry_run; then
    printf 'CLAUDE_CONFIG_DIR=%q\n' "$CLAUDE_CONFIG_DIR"
    printf 'Claude argv:'
    printf ' %q' claude "${claude_args[@]}"
    printf '\nSettings path: %s\n' "$settings_path"
    cat -- "$settings_path"
    exit 0
fi

cd -- "$repo_root"
exec claude "${claude_args[@]}"
