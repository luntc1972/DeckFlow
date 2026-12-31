#!/usr/bin/env bash
set -euo pipefail
umask 077

usage() {
    printf 'Usage: %s <runId> --private-dir <dir> [--agent-cli <path>] [--dry-run]\n' "${0##*/}" >&2
    exit 2
}

fail() {
    printf '%s\n' "$1" >&2
    exit 2
}

if [[ ${DECKFLOW_AGENT_API_KEY+x} ]]; then
    fail 'Unset DECKFLOW_AGENT_API_KEY and put the key in <private-dir>/agent-api.key instead.'
fi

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
unset agent_cli
dry_run=false
while (( $# )); do
    case "$1" in
        --private-dir)
            [[ $# -ge 2 && -z $private_dir && -n $2 && $2 != --* ]] || usage
            private_dir=$2
            shift
            ;;
        --agent-cli)
            [[ $# -ge 2 && ! ${agent_cli+x} ]] || usage
            agent_cli=$2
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

check_cli_literal() {
    local LC_ALL=C
    local literal='^/?[A-Za-z0-9._-]+(/[A-Za-z0-9._-]+)*$'
    # Why: The matcher treats some punctuation as syntax even inside a path.
    if [[ ! $agent_cli =~ $literal || /${agent_cli#/}/ == */./* || /${agent_cli#/}/ == */../* ]]; then
        fail '--agent-cli path must contain only literal ASCII components without empty, . or .. components.'
    fi
    [[ $agent_cli == /* ]] || fail '--agent-cli path must be absolute.'
}
if [[ ${agent_cli+x} ]]; then
    check_cli_literal
fi
agent_cli=${agent_cli-}

skill_dir=$(cd -P -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)
repo_root=$(cd -P -- "$skill_dir/../.." && pwd -P)
[[ -n $private_dir && -d $private_dir ]] || fail '--private-dir must name an existing directory.'
private_dir=$(cd -P -- "$private_dir" && pwd -P && printf '.')
private_dir=${private_dir%$'\n.'}
if contains_dir "$repo_root" "$private_dir" || contains_dir "$private_dir" "$repo_root"; then
    fail '--private-dir must be outside the repository and must not contain it.'
fi
if [[ ${CLAUDE_CONFIG_DIR+x} == x && -z ${CLAUDE_CONFIG_DIR:-} ]]; then
    fail 'CLAUDE_CONFIG_DIR is set but empty. Set it to a directory or unset it.'
fi
claude_config_dir=$(realpath -m -- "${CLAUDE_CONFIG_DIR:-$HOME/.claude}")
if contains_dir "$claude_config_dir" "$private_dir"; then
    fail '--private-dir must be outside the Claude config directory.'
fi

case "$private_dir" in
    *'*'*|*'?'*|*'['*|*']'*|*'('*|*')'*|*'{'*|*'}'*|*','*|*'\'*|*$'\n'*|*$'\r'*)
        fail '--private-dir contains characters that cannot safely be embedded in permission rules.'
        ;;
esac

key_file=$private_dir/agent-api.key
if [[ -L $key_file ]]; then
    fail "$key_file must not be a symlink."
elif [[ -e $key_file ]]; then
    [[ -f $key_file ]] || fail "$key_file must be a regular file."
    key_file_mode=$(stat -c %a -- "$key_file") || fail "Cannot check permissions on $key_file."
    (( (8#$key_file_mode & 077) == 0 )) || fail "$key_file must have no group or other permissions."
    export DECKFLOW_AGENT_API_KEY_FILE=$key_file
else
    unset DECKFLOW_AGENT_API_KEY_FILE
    key_file=
fi

wsl_entries=()
if [[ -n $key_file ]]; then
    wsl_entries+=(DECKFLOW_AGENT_API_KEY_FILE/p)
fi
if [[ ${DECKFLOW_RULINGS_DIR+x} ]]; then
    wsl_entries+=(DECKFLOW_RULINGS_DIR/p)
fi
if [[ ${DECKFLOW_AGENT_API_URL+x} ]]; then
    wsl_entries+=(DECKFLOW_AGENT_API_URL/w)
fi
temp_parent=$(cd -P -- "${TMPDIR:-/tmp}" && pwd -P)
if contains_dir "$repo_root" "$temp_parent"; then
    fail 'TMPDIR must be outside the repository.'
fi
if contains_dir "$claude_config_dir" "$temp_parent" || contains_dir "$private_dir" "$temp_parent"; then
    fail 'TMPDIR must be outside the private directory and the Claude config directory.'
fi

case "$(uname -s)" in
    Darwin) managed_root='/Library/Application Support/ClaudeCode' ;;
    MINGW*|MSYS*|CYGWIN*) managed_root=$(cygpath -u 'C:/Program Files/ClaudeCode') ;;
    *) managed_root=/etc/claude-code ;;
esac
if $dry_run && [[ -n ${DECKFLOW_AGENT_TEST_MANAGED_ROOT:-} ]]; then
    managed_root=$DECKFLOW_AGENT_TEST_MANAGED_ROOT
fi

# Why: The temporary directory path is embedded in a Claude permission rule.
case "$temp_parent" in
    *'*'*|*'?'*|*'['*|*']'*|*'('*|*')'*|*'{'*|*'}'*|*','*|*'\'*|*$'\n'*|*$'\r'*)
        fail 'TMPDIR contains characters that cannot safely be embedded in permission rules.'
        ;;
esac

if [[ -n $agent_cli ]]; then
    canonical_cli=$(realpath -- "$agent_cli" 2>/dev/null) &&
        [[ $canonical_cli == "$agent_cli" ]] || fail '--agent-cli path must be canonical.'
    [[ -f $agent_cli ]] || fail '--agent-cli path must name a regular file.'
    [[ -x $agent_cli ]] || fail '--agent-cli file must be executable by the launching user.'
    publish_dir=${agent_cli%/*}
    publish_dir=${publish_dir:-/}
    for forbidden_dir in "$private_dir" "$claude_config_dir"; do
        if contains_dir "$forbidden_dir" "$agent_cli"; then
            fail "--agent-cli path must be outside the private, session input and Claude config directories: $forbidden_dir"
        fi
    done
    [[ $publish_dir/ != */.git/* ]] || fail '--agent-cli path must be outside any .git directory.'

    # Why: The native apphost loads files from the publish tree.
    symlink=$(find -P "$publish_dir" -type l -print -quit) || fail '--agent-cli could not inspect the publish tree for symbolic links.'
    [[ -z $symlink ]] || fail "--agent-cli publish tree must contain no symbolic links: $symlink"
    cli_stat=$(stat -c '%u %a' -- "$agent_cli") || fail '--agent-cli could not inspect the file ownership and mode.'
    read -r owner cli_mode <<< "$cli_stat"
    [[ $owner == "$EUID" ]] || fail "--agent-cli file must be owned by the launching user: $agent_cli"
    foreign=$(find -P "$publish_dir" ! -uid "$EUID" -print -quit) || fail '--agent-cli could not inspect publish tree ownership.'
    [[ -z $foreign ]] || fail "--agent-cli publish tree must be owned by the launching user: $foreign"
    ancestors=()
    ancestor=$publish_dir
    while [[ $ancestor != / ]]; do
        ancestor=${ancestor%/*}
        ancestor=${ancestor:-/}
        ancestors+=("$ancestor")
        owner=$(stat -c %u -- "$ancestor") || fail "--agent-cli could not inspect ancestor ownership: $ancestor"
        [[ $owner == "$EUID" || $owner == 0 ]] || fail "--agent-cli ancestor must be owned by the launching user or root: $ancestor"
    done
    (( (8#$cli_mode & 022) == 0 )) || fail "--agent-cli file must have no group or other write bits: $agent_cli"
    writable=$(find -P "$publish_dir" -perm /022 -print -quit) || fail '--agent-cli could not inspect publish tree write bits.'
    [[ -z $writable ]] || fail "--agent-cli publish tree must have no group or other write bits: $writable"
    for ancestor in "${ancestors[@]}"; do
        mode=$(stat -c %a -- "$ancestor") || fail "--agent-cli could not inspect ancestor write bits: $ancestor"
        (( (8#$mode & 022) == 0 )) || fail "--agent-cli ancestor must have no group or other write bits: $ancestor"
    done
fi
session_dir=$(mktemp -d "$temp_parent/deckflow-agent.XXXXXXXX")
if [[ -n $agent_cli ]]; then
    trap 'if (( $? != 0 )); then rm -rf -- "$session_dir"; fi' EXIT
fi
input_dir=$session_dir/input
mkdir -m 700 -- "$input_dir"
if [[ -n $agent_cli ]] && contains_dir "$input_dir" "$agent_cli"; then
    fail "--agent-cli path must be outside the private, session input and Claude config directories: $input_dir"
fi
export DECKFLOW_AGENT_INPUT_DIR=$input_dir
wsl_entries+=(DECKFLOW_AGENT_INPUT_DIR/p)
for entry in "${wsl_entries[@]}"; do
    export WSLENV="${WSLENV:+$WSLENV:}$entry"
done

settings_path=$session_dir/settings.json
prompt_path=$session_dir/system-prompt.md

python3 - "$skill_dir/claude-settings.json" "$settings_path" "$private_dir" "$claude_config_dir" "$repo_root" "$managed_root" "$run_id" "$input_dir" "$agent_cli" <<'PY'
import json
import re
import sys
from fnmatch import fnmatchcase
from itertools import product
from posixpath import normpath
from pathlib import Path

agent_verbs = ("status", "compare", "observe", "discover", "preview", "ruling")
owner_verbs = ("apply", "reject", "rollback", "finish")
project_prefixes = ("dotnet run --project DeckFlow.CLI --", "dotnet run --project DeckFlow.CLI --no-build --")


def require_owner_denies(deny, prefixes, source):
    for prefix in prefixes:
        for verb in owner_verbs:
            rule = f"Bash({prefix} agent {verb}:*)"
            if rule not in deny:
                print(f"Invalid {source}: missing owner deny rule {rule!r}.", file=sys.stderr)
                sys.exit(2)


def reject_non_json_constant(value):
    raise ValueError(f"invalid JSON constant {value}")


def matches_path(pattern, parts):
    # Each entry tracks whether the pattern so far matches that path prefix.
    matches = [True] + [False] * len(parts)
    for segment in pattern:
        if segment == "**":
            for index in range(1, len(matches)):
                matches[index] = matches[index] or matches[index - 1]
        else:
            matches = [False] + [
                matched and fnmatchcase(part, segment)
                for matched, part in zip(matches, parts)
            ]
    return matches[-1]


def overlaps_input_write(rule, input_dir, repo_root, settings_path):
    match = re.fullmatch(r"(?:Write|Edit|MultiEdit|NotebookEdit)(?:\((.*)\))?", rule)
    if match is None:
        return False
    pattern = match[1]
    if not pattern:
        return True
    # Why: Unsupported patterns must stop launch before an inherited allow becomes a deny.
    if not re.fullmatch(r"(?:[^{}\\]|\{[^,{}\\]+(?:,[^,{}\\]+)+\})*", pattern):
        raise ValueError("unsupported path pattern")
    alternatives = [
        part[1:-1].split(",") if part.startswith("{") else [part]
        for part in re.split(r"(\{[^{}]+\})", pattern)
    ]
    directories = (input_dir, *input_dir.parents)
    subdirectory = input_dir / "sub"
    candidates = (*directories, input_dir / "change.json", subdirectory / "change.json")
    directory_candidates = (*directories, subdirectory)
    for parts in product(*alternatives):
        if matches_input_pattern("".join(parts), candidates, directory_candidates, repo_root, settings_path):
            return True
    return False


def matches_input_pattern(pattern, candidates, directory_candidates, repo_root, settings_path):
    if "/" not in pattern:
        return any(fnmatchcase(path.name, pattern) for path in candidates)

    directory_only = pattern.endswith("/")
    if directory_only and pattern.count("/") == 1 and pattern not in ("/", "./", "../"):
        return any(fnmatchcase(path.name, pattern[:-1]) for path in directory_candidates)
    if pattern.startswith("**/"):
        parts = Path(normpath(pattern)).parts
        # Why: If ".." removes the leading globstar, retain working-directory resolution.
        if parts and parts[0] == "**":
            paths = directory_candidates if directory_only else candidates
            return any(matches_path(parts, path.parts) for path in paths)

    # Why: Claude distinguishes absolute, home-relative, settings-relative, and working-directory rules.
    if pattern.startswith("//"):
        path_pattern = Path(pattern[1:])
    elif pattern.startswith("~/"):
        path_pattern = Path.home() / pattern[2:]
    elif pattern.startswith("/"):
        settings_dir = settings_path.parent
        base = repo_root if settings_dir == repo_root / ".claude" else settings_dir
        path_pattern = base / pattern[1:]
    else:
        path_pattern = repo_root / pattern
    normalized_parts = Path(normpath(path_pattern)).parts
    return any(matches_path(normalized_parts, path.parts) for path in candidates)


def overlaps_approved_bash(rule, commands):
    if rule == "Bash":
        return True
    if not rule.startswith("Bash(") or not rule.endswith(")"):
        return False

    pattern = rule[5:-1]
    if pattern.endswith(":*"):
        pattern = pattern[:-2] + " *"
    literal_prefix, wildcard, _ = pattern.partition("*")
    # After the first wildcard, the rest of the pattern can be supplied as arguments.
    for command in commands:
        argument_prefix = command + " "
        if (pattern == command or literal_prefix.startswith(argument_prefix)
                or (wildcard and argument_prefix.startswith(literal_prefix))):
            return True
    return False


def on_disk_spelling(path):
    resolved = Path("/")
    try:
        for component in Path(path).parts[1:]:
            matches = [child for child in resolved.iterdir()
                       if child.name.casefold() == component.casefold()]
            exact = next((child for child in matches if child.name == component), None)
            if exact is None and len(matches) != 1:
                return path
            resolved = exact if exact is not None else matches[0]
    except OSError:
        return path
    return str(resolved)


template, output, private_dir, user_config, repo_root, managed_root, run_id, input_dir, agent_cli = sys.argv[1:]
# Why: Unreadable or malformed templates must fail with a launcher diagnostic.
try:
    settings = json.loads(Path(template).read_text(encoding="utf-8"))
except (OSError, UnicodeDecodeError, ValueError, RecursionError) as error:
    print(f"Invalid settings template: cannot read {template}: {error}", file=sys.stderr)
    sys.exit(2)
# Why: The launcher writes the entire template to the supervised settings file.
if not isinstance(settings, dict):
    print("Invalid settings template: settings must be a JSON object.", file=sys.stderr)
    sys.exit(2)
for key in sorted(settings.keys() - {"permissions"}):
    print(f"Invalid settings template: unexpected key '{key}'.", file=sys.stderr)
    sys.exit(2)

# Why: Only the permission mode and rule arrays belong in the supervised template.
permissions = settings.get("permissions")
if not isinstance(permissions, dict):
    print("Invalid settings template: permissions must be a JSON object.", file=sys.stderr)
    sys.exit(2)
for key in sorted(permissions.keys() - {"defaultMode", "allow", "deny"}):
    print(f"Invalid settings template: unexpected permissions key '{key}'.", file=sys.stderr)
    sys.exit(2)

# Why: Supervised launches must use manual permission mode.
if permissions.get("defaultMode") != "manual":
    print("Invalid settings template: permissions.defaultMode must be 'manual'.", file=sys.stderr)
    sys.exit(2)

# Why: The launcher validates and extends both rule arrays.
for name in ("allow", "deny"):
    if not isinstance(permissions.get(name), list):
        print(f"Invalid settings template: permissions.{name} must be an array.", file=sys.stderr)
        sys.exit(2)

# Why: Deny rules must be strings before the launcher uses them as set members.
for rule in permissions["deny"]:
    if not isinstance(rule, str):
        print(f"Invalid settings template: unexpected deny rule {rule!r}.", file=sys.stderr)
        sys.exit(2)

template_allow = {f"Bash({prefix} agent {verb}:*)" for prefix in project_prefixes for verb in agent_verbs}
for rule in permissions["allow"]:
    if not isinstance(rule, str) or rule not in template_allow:
        print(f"Invalid settings template: unexpected allow rule {rule!r}.", file=sys.stderr)
        sys.exit(2)
require_owner_denies(permissions["deny"], project_prefixes, "settings template")

permissions["deny"].extend(["Bash(*DECKFLOW_AGENT_API_KEY*)", "Bash(*agent-api.key*)"])
private_paths = [private_dir]
if re.match(r"^/mnt/[A-Za-z](?:/|$)", private_dir):
    private_paths.extend((private_dir.lower(), on_disk_spelling(private_dir)))
for path in dict.fromkeys(private_paths):
    permissions["deny"].extend([f"Read(/{path}/**)", f"Bash(*{path}*)"])

if agent_cli:
    permissions["allow"] = [f"Bash({agent_cli} agent {verb} {run_id}:*)" for verb in agent_verbs]
    if (sum(rule.startswith("Bash(") for rule in permissions["allow"]) != 6
            or any("dotnet run" in rule for rule in permissions["allow"])):
        print("Invalid binary-mode allow list: expected six Bash rules and no dotnet run rule.", file=sys.stderr)
        sys.exit(2)
    permissions["deny"].extend(f"Bash({agent_cli} agent {verb}:*)" for verb in ("init", "import", *owner_verbs))
else:
    permissions["allow"] = [f"{rule[:-3]} {run_id}:*)" for rule in permissions["allow"]]
approved = set(permissions["allow"])
approved_commands = [rule[5:-3] for rule in approved]
# Why: Claude Code matches Write tool calls against Edit rules and ignores path-scoped Write rules.
permissions["allow"].append(f"Edit(/{input_dir}/**)")
# Why: An added directory can supply Claude configuration, and case-insensitive volumes accept any case spelling.
config_segment = ".[cC][lL][aA][uU][dD][eE]"
permissions["deny"].extend([f"Edit(/{input_dir}/{config_segment}/**)", f"Edit(/{input_dir}/**/{config_segment}/**)"])
denied = set(permissions["deny"])
inherited_files = [
    directory / name
    for directory in (Path(user_config), Path(repo_root) / ".claude")
    for name in ("settings.json", "settings.local.json")
]
managed_dir = Path(managed_root)
inherited_files.append(managed_dir / "managed-settings.json")
drop_in_dir = managed_dir / "managed-settings.d"
try:
    inherited_files.extend(sorted(
        (path for path in drop_in_dir.iterdir() if path.name.endswith(".json")),
        key=lambda path: path.name,
    ))
except FileNotFoundError:
    pass
except OSError as error:
    print(f"Cannot read Claude managed settings directory {drop_in_dir}: {error}", file=sys.stderr)
    sys.exit(2)
for path in inherited_files:
    try:
        with path.open(encoding="utf-8") as source:
            config = json.load(source, parse_constant=reject_non_json_constant)
        if not isinstance(config, dict):
            raise ValueError("settings must be a JSON object")
        # Why: Inherited settings must not override the supervised agent environment.
        # Windows environment names ignore case, and WSLENV decides which variables reach the Windows CLI.
        env = config.get("env", {})
        if not isinstance(env, dict):
            raise ValueError("env must be a JSON object")
        for key in sorted(env):
            if key.upper().startswith("DECKFLOW_AGENT_") or key.upper() == "WSLENV":
                print(f"Cannot launch: {path} sets {key} in env.", file=sys.stderr)
                sys.exit(2)
        inherited_permissions = config.get("permissions", {})
        if not isinstance(inherited_permissions, dict):
            raise ValueError("permissions must be a JSON object")
        inherited_allow = inherited_permissions.get("allow", [])
        if not isinstance(inherited_allow, list) or not all(isinstance(rule, str) for rule in inherited_allow):
            raise ValueError("permissions.allow must be an array of strings")
    except FileNotFoundError:
        continue
    except (OSError, ValueError, RecursionError) as error:
        print(f"Cannot read Claude settings {path}: {error}", file=sys.stderr)
        sys.exit(2)

    for rule in inherited_allow:
        if rule not in approved and rule not in denied:
            if overlaps_approved_bash(rule, approved_commands):
                print(f"Cannot deny inherited Bash rule {rule!r} from {path}: it overlaps an approved DeckFlow agent command.",
                      file=sys.stderr)
                sys.exit(2)
            try:
                overlaps_input = overlaps_input_write(rule, Path(input_dir), Path(repo_root), path)
            except (ValueError, RecursionError) as error:
                print(f"Cannot interpret inherited write rule {rule!r} from {path}: {error}.", file=sys.stderr)
                sys.exit(2)
            if overlaps_input:
                print(f"Cannot deny inherited write rule {rule!r} from {path}: it overlaps the DeckFlow agent session input directory.",
                      file=sys.stderr)
                sys.exit(2)
            permissions["deny"].append(rule)
            denied.add(rule)

for rule in permissions["allow"]:
    if any(verb in owner_verbs for verb in re.findall(r" agent ([^\s:*)]+)", rule)):
        print(f"Invalid final settings: owner verb in allow rule {rule!r}.", file=sys.stderr)
        sys.exit(2)
active_prefixes = (*project_prefixes, agent_cli) if agent_cli else project_prefixes
require_owner_denies(permissions["deny"], active_prefixes, "final settings")
Path(output).write_text(json.dumps(settings, indent=2) + "\n", encoding="utf-8")
PY

write_prompt() {
    printf 'Use the following local skill for this supervised DeckFlow session. The user supplied run ID %s.\n\n' "$run_id"
    printf 'The session preview input directory (DECKFLOW_AGENT_INPUT_DIR) is %s.\n\n' "$input_dir"
    if [[ -n $agent_cli ]]; then
        printf 'For this run, start with `%s agent status %s --context`.\n\n' "$agent_cli" "$run_id"
    fi
    sed '1,/^---$/d' "$skill_dir/SKILL.md"
    printf '\n## Appended command reference\n\n'
    cat -- "$skill_dir/references/commands.md"
}
if [[ -n $agent_cli ]]; then
    # Why: Render both sources together and fail closed if either adds an unhandled command form.
    write_prompt | sed -E \
        -e 's/`dotnet run --project DeckFlow\.CLI --` or `dotnet run --project DeckFlow\.CLI --no-build --`/`dotnet run --project DeckFlow.CLI --`/g' \
        -e "s|dotnet run --project DeckFlow\\.CLI( --no-build)? --|$agent_cli|g" \
        -e 's|The launcher auto-allows the documented prefixes for status, compare, observe, discover, preview, and ruling, with and without `--no-build`\.|'"The launcher auto-allows only \`$agent_cli agent <verb> $run_id\` for status, compare, observe, discover, preview, and ruling.|" > "$prompt_path"
    rendered_prompt=$(<"$prompt_path")
    if [[ ${rendered_prompt,,} =~ dotnet(\.exe)?[[:space:]]+run ]]; then
        fail 'Binary-mode prompt contains an unhandled dotnet run command.'
    fi
    if [[ $rendered_prompt == *--no-build* ]]; then
        fail 'Binary-mode prompt contains an unhandled --no-build option.'
    fi
else
    write_prompt > "$prompt_path"
fi

claude_args=(
    --settings "$settings_path"
    --permission-mode manual
    --add-dir "$input_dir"
    --append-system-prompt-file "$prompt_path"
)
if $dry_run; then
    printf 'Claude argv:'
    printf ' %q' claude "${claude_args[@]}"
    if [[ -n $key_file ]]; then
        printf '\nDECKFLOW_AGENT_API_KEY_FILE=%s' "$DECKFLOW_AGENT_API_KEY_FILE"
    fi
    if (( ${#wsl_entries[@]} )); then
        printf '\nWSLENV adds %s' "${wsl_entries[@]}"
    fi
    printf '\nDECKFLOW_AGENT_INPUT_DIR=%s' "$input_dir"
    printf '\nSettings path: %s\n' "$settings_path"
    cat -- "$settings_path"
    exit 0
fi

cd -- "$repo_root"
if [[ -n ${CLAUDE_CONFIG_DIR:-} ]]; then
    export CLAUDE_CONFIG_DIR=$claude_config_dir
fi
export DECKFLOW_AGENT_RUN_ID=$run_id
export DECKFLOW_AGENT_SUPERVISED=1
export WSLENV="${WSLENV:+$WSLENV:}DECKFLOW_AGENT_RUN_ID/w:DECKFLOW_AGENT_SUPERVISED/w"
exec claude "${claude_args[@]}"
