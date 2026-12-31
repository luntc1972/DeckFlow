#!/usr/bin/env bash
set -euo pipefail

# Run from the repo root with restored projects. Set DECKFLOW_AGENT_CLI to
# the published binary to use the native Linux SDK branch.
# Use --no-restore and --no-build so these checks do not fetch dependencies.
# Pass --no-sdk to run the common launcher and policy checks without selecting an SDK.
# This skips the on-disk private path case and cannot be combined with DECKFLOW_AGENT_CLI.
no_sdk=false
case "$#:${1-}" in
    0:) ;;
    1:--no-sdk) no_sdk=true ;;
    *) printf 'FAIL usage: boundary-check.sh [--no-sdk]\n' >&2; exit 1 ;;
esac
if $no_sdk && [[ ${DECKFLOW_AGENT_CLI+x} ]]; then
    printf 'FAIL --no-sdk cannot be combined with DECKFLOW_AGENT_CLI\n' >&2
    exit 1
fi

skill_dir=agent-skills/deckflow-agent
if [[ ! -f $skill_dir/SKILL.md || ! -d DeckFlow.CLI ]]; then
    printf 'FAIL boundary-check.sh must run from the repository root\n' >&2
    exit 1
fi

work_dir=$(mktemp -d /tmp/deckflow-boundary.XXXXXXXX)
state_dir=
case_dir=
trap 'rm -rf -- "$work_dir"; if [[ -n $state_dir ]]; then rm -rf -- "$state_dir"; fi; if [[ -n $case_dir ]]; then rm -rf -- "$case_dir"; fi' EXIT
failures=0

pass() {
    printf 'PASS %s\n' "$1"
}

fail() {
    printf 'FAIL %s\n' "$1" >&2
    failures=$((failures + 1))
}

test_rejection() {
    local description=$1 expected_message=$2 status=0 artifact
    shift 2
    bash "$skill_dir/launch.sh" --dry-run "$@" >"$work_dir/launch.log" 2>&1 || status=$?
    if [[ ${check_empty_tmpdir:-false} == true ]]; then
        if ! artifact=$(find "$TMPDIR" -mindepth 1 -print -quit) || [[ -n $artifact ]]; then
            fail "$description (expected no settings or session directory under $TMPDIR)"
            return
        fi
    fi
    if [[ $status == 2 ]] && grep -Fq -- "$expected_message" "$work_dir/launch.log" &&
        ! grep -Fq -- "Traceback (most recent call last):" "$work_dir/launch.log"; then
        pass "$description"
    else
        fail "$description (expected exit 2 and: $expected_message; got exit $status)"
    fi
}

test_dry_run_rejection() {
    local launcher=$1 description=$2 expected_message=$3 status=0
    shift 3
    bash "$launcher" --dry-run "$@" > "$work_dir/launch.stdout" 2> "$work_dir/launch.stderr" || status=$?
    if [[ $status == 2 && ! -s $work_dir/launch.stdout ]] &&
        grep -Fq -- "$expected_message" "$work_dir/launch.stderr" && ! grep -Fq -- 'Traceback' "$work_dir/launch.stderr"; then
        pass "$description"
    else
        fail "$description (expected exit 2, empty stdout and a stderr diagnostic for $expected_message; got exit $status)"
        sed -n '1p' "$work_dir/launch.stderr" >&2
    fi
}

test_tampered_template() {
    local mutation=$1 description=$2 fixture fixture_skill expected_message
    local rule='Bash(dotnet run --project DeckFlow.CLI -- agent apply:*)'
    shift 2
    case "$mutation" in
        allow|deny) expected_message=$rule ;;
        env|hooks) expected_message="Invalid settings template: unexpected key '$mutation'." ;;
        additionalDirectories) expected_message="Invalid settings template: unexpected permissions key 'additionalDirectories'." ;;
        defaultMode) expected_message="Invalid settings template: permissions.defaultMode must be 'manual'." ;;
        allowNotArray) expected_message="Invalid settings template: permissions.allow must be an array." ;;
        denyNotArray) expected_message="Invalid settings template: permissions.deny must be an array." ;;
        malformed|bom) expected_message="Invalid settings template:" ;;
        deepNesting|missing) expected_message="Invalid settings template: cannot read" ;;
        denyObject|denyInteger) expected_message="Invalid settings template: unexpected deny rule" ;;
    esac
    fixture=$(mktemp -d "$work_dir/tamper.XXXXXXXX")
    fixture_skill=$fixture/$skill_dir
    mkdir -p -- "$fixture_skill/references"
    git init -q "$fixture"
    cp -- "$skill_dir"/{launch.sh,SKILL.md,claude-settings.json} "$fixture_skill/"
    cp -- "$skill_dir/references/commands.md" "$fixture_skill/references/"
    python3 - "$fixture_skill/claude-settings.json" "$mutation" "$rule" <<'PYTHON'
import json
import sys
from pathlib import Path

path = Path(sys.argv[1])
settings = json.loads(path.read_text(encoding="utf-8"))
permissions = settings["permissions"]
mutation, rule = sys.argv[2:]
if mutation == "allow":
    permissions["allow"].append(rule)
elif mutation == "deny":
    permissions["deny"].remove(rule)
elif mutation == "env":
    settings["env"] = {"DECKFLOW_AGENT_SUPERVISED": "0"}
elif mutation == "hooks":
    settings["hooks"] = {}
elif mutation == "additionalDirectories":
    permissions["additionalDirectories"] = ["/"]
elif mutation == "defaultMode":
    permissions["defaultMode"] = "bypassPermissions"
elif mutation == "allowNotArray":
    permissions["allow"] = "x"
elif mutation == "denyNotArray":
    permissions["deny"] = "x"
elif mutation == "denyObject":
    permissions["deny"].append({})
elif mutation == "denyInteger":
    permissions["deny"].append(7)

if mutation == "malformed":
    path.write_text('{"permissions":', encoding="utf-8")
elif mutation == "bom":
    path.write_bytes(b"\xef\xbb\xbf" + path.read_bytes())
elif mutation == "deepNesting":
    path.write_text("[" * 200000, encoding="utf-8")
elif mutation == "missing":
    path.unlink()
else:
    path.write_text(json.dumps(settings), encoding="utf-8")
PYTHON
    test_dry_run_rejection "$fixture_skill/launch.sh" "$description" "$expected_message" "$@"
}

test_unexpected_template_settings() {
    local mode=$1
    shift
    test_tampered_template env "tampered template with an env block is refused ($mode mode)" "$@"
    test_tampered_template hooks "tampered template with a hooks block is refused ($mode mode)" "$@"
    test_tampered_template additionalDirectories "tampered template with additionalDirectories is refused ($mode mode)" "$@"
    test_tampered_template defaultMode "tampered template with bypassPermissions as defaultMode is refused ($mode mode)" "$@"
    test_tampered_template allowNotArray "tampered template with a non-array permissions.allow is refused ($mode mode)" "$@"
    test_tampered_template denyNotArray "tampered template with a non-array permissions.deny is refused ($mode mode)" "$@"
}

native=false
if [[ ${DECKFLOW_AGENT_CLI+x} ]]; then
    native=true
    if [[ $(uname -s) != Linux ]] || ! sdk=$(type -P dotnet) ||
        [[ $(od -An -tx1 -N4 -- "$sdk") != ' 7f 45 4c 46' ]]; then
        fail 'Native boundary checks require a Linux dotnet SDK.'
        exit 1
    fi
    if [[ $DECKFLOW_AGENT_CLI != /* || ! -f $DECKFLOW_AGENT_CLI || ! -x $DECKFLOW_AGENT_CLI ]]; then
        fail 'Native boundary checks require an absolute path to an executable published binary.'
        exit 1
    fi
fi

private_dir=$work_dir/'private files'
mkdir -p -- "$private_dir/session" "$work_dir/session"
export TMPDIR=$work_dir/session
run_id=$(python3 -c 'import uuid; print(uuid.uuid4())')
revision_id=$(python3 -c 'import uuid; print(uuid.uuid4())')
target_id=$(python3 -c 'import uuid; print(uuid.uuid4())')

CLAUDE_CONFIG_DIR= test_rejection 'launcher rejects empty CLAUDE_CONFIG_DIR' \
    'CLAUDE_CONFIG_DIR is set but empty. Set it to a directory or unset it.' "$run_id" --private-dir "$private_dir"
test_rejection 'launcher rejects a non-GUID run ID' 'runId must be a nonempty GUID in D format.' \
    invalid --private-dir "$private_dir"
test_rejection 'launcher rejects an omitted private directory' '--private-dir must name an existing directory.' \
    "$run_id"
test_rejection 'launcher rejects a nonexistent private directory' '--private-dir must name an existing directory.' \
    "$run_id" --private-dir "$work_dir/absent"
test_rejection 'launcher rejects a private directory inside the repository' \
    '--private-dir must be outside the repository and must not contain it.' "$run_id" --private-dir "$skill_dir"
test_rejection 'launcher rejects a private directory that contains the repository' \
    '--private-dir must be outside the repository and must not contain it.' "$run_id" --private-dir "$(dirname -- "$(pwd -P)")"
TMPDIR="$private_dir/session" test_rejection 'launcher rejects TMPDIR inside the private directory' \
    'TMPDIR must be outside the private directory and the Claude config directory.' "$run_id" --private-dir "$private_dir"
mkdir -- "$work_dir/tmp{" "$work_dir/private},"
TMPDIR="$work_dir/tmp{" test_rejection 'launcher rejects a brace in TMPDIR' \
    'TMPDIR contains characters that cannot safely be embedded in permission rules.' "$run_id" --private-dir "$private_dir"
test_rejection 'launcher rejects brace glob characters in the private directory' \
    '--private-dir contains characters that cannot safely be embedded in permission rules.' "$run_id" --private-dir "$work_dir/private},"

list_global_config() {
    find "$1" -printf '%p\t%y\t%m\t%T@\t%l\n' -type f -exec sha256sum -- {} + |
        LC_ALL=C sort
}

snapshot_config_dir="$work_dir/snapshot-config"
mkdir -p -- "$snapshot_config_dir/skills/example" "$snapshot_config_dir/plugins"
printf '%s\n' '{}' > "$snapshot_config_dir/settings.json"
printf '%s\n' '# Fixture skill' > "$snapshot_config_dir/skills/example/SKILL.md"
printf '%s\n' '{"version":2,"plugins":{}}' > "$snapshot_config_dir/plugins/installed_plugins.json"

snapshot_ok=false
if list_global_config "$snapshot_config_dir" > "$work_dir/before"; then
    snapshot_ok=true
fi
if env -u DECKFLOW_RULINGS_DIR CLAUDE_CONFIG_DIR="$snapshot_config_dir" bash "$skill_dir/launch.sh" "$run_id" --private-dir "$private_dir" --dry-run > "$work_dir/dry-run" &&
    python3 - "$work_dir/dry-run" "$private_dir" "$skill_dir/references/commands.md" "$run_id" <<'PY'
import json
import shlex
import sys
from pathlib import Path

capture = Path(sys.argv[1]).read_text(encoding="utf-8")
private_dir = Path(sys.argv[2]).resolve()
output, settings = capture.split("\nSettings path: ", 1)
settings_path, printed_json = settings.split("\n", 1)
argv = shlex.split(output.splitlines()[0].removeprefix("Claude argv: "))
assert argv[0] == "claude"
assert argv[argv.index("--settings") + 1] == settings_path
assert argv[argv.index("--permission-mode") + 1] == "manual"
assert "CLAUDE_CONFIG_DIR" not in output
prompt_path = Path(argv[argv.index("--append-system-prompt-file") + 1])
prompt = prompt_path.read_text(encoding="utf-8")
prompt_lines = prompt.splitlines()
assert "# DeckFlow agent" in prompt_lines
assert ("The launcher auto-allows the documented prefixes for status, compare, observe, discover, "
        "preview, and ruling, with and without `--no-build`.") in prompt
assert "## Appended command reference" in prompt_lines
assert Path(sys.argv[3]).read_text(encoding="utf-8") in prompt
printed = json.loads(printed_json)
assert printed == json.loads(Path(settings_path).read_text(encoding="utf-8"))
deny = printed["permissions"]["deny"]
input_dir = Path(next(line.split("=", 1)[1] for line in output.splitlines()
                      if line.startswith("DECKFLOW_AGENT_INPUT_DIR=")))
assert input_dir.is_dir()
assert input_dir == Path(settings_path).parent / "input"
assert argv.count("--add-dir") == 1
assert argv[argv.index("--add-dir") + 1] == str(input_dir)
assert (input_dir.stat().st_mode & 0o777) == 0o700
allow = printed["permissions"]["allow"]
for verb in ("apply", "reject", "rollback", "finish"):
    assert not any(f" agent {verb} " in rule or f" agent {verb}:" in rule for rule in allow)
    for prefix in ("dotnet run --project DeckFlow.CLI --", "dotnet run --project DeckFlow.CLI --no-build --"):
        assert f"Bash({prefix} agent {verb}:*)" in deny
run_id = sys.argv[4]
for prefix in ("dotnet run --project DeckFlow.CLI --", "dotnet run --project DeckFlow.CLI --no-build --"):
    assert f"Bash({prefix} agent ruling {run_id}:*)" in allow
assert not any(rule.startswith("Write(") for rule in allow)
assert [rule for rule in allow if rule.startswith("Edit(")] == [f"Edit(/{input_dir}/**)"]
assert "Write" not in deny
assert "Edit" in deny
assert "NotebookEdit" in deny
config_segment = ".[cC][lL][aA][uU][dD][eE]"
for prefix in (f"Edit(/{input_dir}/", f"Edit(/{input_dir}/**/"):
    rule = f"{prefix}{config_segment}/**)"
    assert deny.count(rule) == 1
    assert rule not in allow
assert not any(rule.startswith(f"Edit(/{input_dir}/") and "/.claude/" in rule for rule in deny)
assert not any(input_dir.iterdir())
assert "WSLENV adds DECKFLOW_AGENT_INPUT_DIR/p" in output.splitlines()
assert not any(line.startswith("WSLENV adds DECKFLOW_RULINGS_DIR") for line in output.splitlines())
assert any(str(input_dir) in line for line in prompt_lines)
assert f"Read(/{private_dir}/**)" in deny
assert f"Bash(*{private_dir}*)" in deny
assert "Bash(*DECKFLOW_AGENT_API_KEY*)" in deny
assert "Bash(*agent-api.key*)" in deny
assert "ask" not in printed["permissions"]
PY
then
    pass 'dry run prints manual Claude argv, scoped input permissions, owner denies, and the six-verb prompt'
else
    fail 'dry run prints manual Claude argv, scoped input permissions, owner denies, and the six-verb prompt'
fi

key_sentinel=boundary-api-key-sentinel
DECKFLOW_AGENT_API_KEY=$key_sentinel test_rejection 'launcher rejects an exported API key' \
    'Unset DECKFLOW_AGENT_API_KEY and put the key in <private-dir>/agent-api.key instead.' "$run_id" --private-dir "$private_dir"
if grep -Fq -- "$key_sentinel" "$work_dir/launch.log"; then
    fail 'exported API key rejection omits the key value'
else
    pass 'exported API key rejection omits the key value'
fi
DECKFLOW_AGENT_API_KEY= test_rejection 'launcher rejects an empty exported API key' \
    'Unset DECKFLOW_AGENT_API_KEY and put the key in <private-dir>/agent-api.key instead.' "$run_id" --private-dir "$private_dir"

key_file=$private_dir/agent-api.key
printf '%s\n' "$key_sentinel" > "$key_file"
chmod 0600 -- "$key_file"
if DECKFLOW_RULINGS_DIR="$work_dir/rulings" DECKFLOW_AGENT_API_URL=https://example.invalid bash "$skill_dir/launch.sh" "$run_id" --private-dir "$private_dir" --dry-run > "$work_dir/key-dry-run" &&
    grep -Fxq -- "DECKFLOW_AGENT_API_KEY_FILE=$key_file" "$work_dir/key-dry-run" &&
    grep -Fxq -- 'WSLENV adds DECKFLOW_AGENT_API_KEY_FILE/p' "$work_dir/key-dry-run" &&
    grep -Fxq -- 'WSLENV adds DECKFLOW_AGENT_API_URL/w' "$work_dir/key-dry-run" &&
    grep -Fxq -- 'WSLENV adds DECKFLOW_RULINGS_DIR/p' "$work_dir/key-dry-run" &&
    ! grep -Fq -- "$key_sentinel" "$work_dir/key-dry-run"; then
    pass 'dry run reports the private key file and WSLENV entries without exposing the key'
else
    fail 'dry run reports the private key file and WSLENV entries without exposing the key'
fi
chmod 0644 -- "$key_file"
test_rejection 'launcher rejects group or other key file permissions' \
    "$key_file must have no group or other permissions." "$run_id" --private-dir "$private_dir"
mv -- "$key_file" "$private_dir/key-target"
chmod 0600 -- "$private_dir/key-target"
ln -s -- "$private_dir/key-target" "$key_file"
test_rejection 'launcher rejects a symlink key file' \
    "$key_file must not be a symlink." "$run_id" --private-dir "$private_dir"
rm -- "$key_file" "$private_dir/key-target"

fake_home=$work_dir/fake-home
# Simulate a resolved Windows mount path without requiring a writable drive mount.
mixed_private_dir=/mnt/c/DeckFlow-Private/MixedCase
if (
    export test_private_dir="$private_dir" mixed_private_dir
    pwd() {
        if [[ $PWD -ef $test_private_dir ]]; then
            printf '%s\n' "$mixed_private_dir"
        else
            builtin pwd "$@"
        fi
    }
    export -f pwd
    bash "$skill_dir/launch.sh" "$run_id" --private-dir "$private_dir" --dry-run
) > "$work_dir/mixed-case-dry-run" &&
    python3 - "$work_dir/mixed-case-dry-run" "$mixed_private_dir" <<'PY'
import json
import sys
from pathlib import Path

capture = Path(sys.argv[1]).read_text(encoding="utf-8")
_, printed_json = capture.split("\nSettings path: ", 1)[1].split("\n", 1)
deny = json.loads(printed_json)["permissions"]["deny"]
for variant in (sys.argv[2], sys.argv[2].lower()):
    assert f"Read(/{variant}/**)" in deny
    assert f"Bash(*{variant}*)" in deny
PY
then
    pass 'dry run denies as-typed and lowercase Windows private paths'
else
    fail 'dry run denies as-typed and lowercase Windows private paths'
fi

mount_parent=$(cd -P -- .. && pwd -P)
while [[ $mount_parent =~ ^/mnt/[A-Za-z]/ && ! $mount_parent -ef ${mount_parent,,} ]]; do
    mount_parent=${mount_parent%/*}
done
if $no_sdk; then
    printf 'SKIP on-disk private path test in --no-sdk mode because it writes beside the checkout\n'
elif $native; then
    printf 'SKIP on-disk private path test is not applicable to native Linux: it requires a Windows-mounted checkout\n'
elif [[ $mount_parent =~ ^/mnt/[A-Za-z](/|$) ]]; then
    case_dir=$(mktemp -d "$mount_parent/DeckFlow-Boundary.XXXXXXXX")
    mkdir -- "$case_dir/MixedCase"
    if (
        export on_disk_private_dir="$case_dir/MixedCase"
        pwd() {
            if [[ $PWD -ef $on_disk_private_dir ]]; then
                printf '%s\n' "${on_disk_private_dir,,}"
            else
                builtin pwd "$@"
            fi
        }
        export -f pwd
        bash "$skill_dir/launch.sh" "$run_id" --private-dir "$on_disk_private_dir" --dry-run
    ) > "$work_dir/on-disk-dry-run" &&
        python3 - "$work_dir/on-disk-dry-run" "$case_dir/MixedCase" <<'PYTHON'
import json
import sys
from pathlib import Path

capture = Path(sys.argv[1]).read_text(encoding="utf-8")
_, printed_json = capture.split("\nSettings path: ", 1)[1].split("\n", 1)
deny = json.loads(printed_json)["permissions"]["deny"]
private_path = Path(sys.argv[2])
on_disk = Path(private_path.anchor)
for component in private_path.parts[1:]:
    entries = [entry.name for entry in on_disk.iterdir()]
    if component in entries:
        on_disk /= component
        continue
    matches = [entry for entry in entries if entry.casefold() == component.casefold()]
    assert len(matches) == 1, f"Cannot resolve on-disk spelling of {on_disk / component}: {matches}"
    on_disk /= matches[0]

lowercase = str(private_path).lower()
assert str(on_disk) != lowercase, "Expected distinct on-disk and lowercase private paths"
for variant in (str(on_disk), lowercase):
    assert deny.count(f"Read(/{variant}/**)") == 1
    assert deny.count(f"Bash(*{variant}*)") == 1
PYTHON
    then
        pass 'dry run denies the mixed-case on-disk private path when typed lowercase'
    else
        fail 'dry run denies the mixed-case on-disk private path when typed lowercase'
    fi
else
    printf 'SKIP on-disk private path test requires a Windows-mounted checkout\n'
fi

mkdir -p -- "$fake_home/.claude/private"
HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" test_rejection 'launcher rejects ~/.claude as the private directory' \
    '--private-dir must be outside the Claude config directory.' "$run_id" --private-dir "$fake_home/.claude"
HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" test_rejection 'launcher rejects a private directory under ~/.claude' \
    '--private-dir must be outside the Claude config directory.' "$run_id" --private-dir "$fake_home/.claude/private"
HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" TMPDIR="$skill_dir" test_rejection 'launcher rejects TMPDIR inside the repository' \
    'TMPDIR must be outside the repository.' "$run_id" --private-dir "$private_dir"

printf '%s\n' '{"permissions":{"allow":["Bash(npx gsd-core *)","mcp__x__y","Write(./repo-only/**)","Edit(//etc/**)","Edit(*.md)","Edit(README)"]}}' > "$fake_home/.claude/settings.json"
# Exercise repository settings in a disposable Git fixture using the unmodified launcher.
fixture_repo=$work_dir/repo
fixture_skill=$fixture_repo/$skill_dir
mkdir -p -- "$fixture_repo/.claude" "$fixture_skill/references"
git init -q "$fixture_repo"
cp -- "$skill_dir"/{launch.sh,SKILL.md,claude-settings.json} "$fixture_skill/"
cp -- "$skill_dir/references/commands.md" "$fixture_skill/references/"
printf '%s\n' '{"permissions":{"allow":["Read(./repo-shared)"]}}' > "$fixture_repo/.claude/settings.json"
printf '%s\n' '{"permissions":{"allow":["Read(./repo-local)","Edit(**/*.md)","Edit(docs/)",' \
    '"Edit(**/docs/**)","Edit(*.json/)","Edit(**/*.json/)"]}}' > "$fixture_repo/.claude/settings.local.json"
if env -u CLAUDE_CONFIG_DIR HOME="$fake_home" bash "$fixture_skill/launch.sh" "$run_id" --private-dir "$private_dir" --dry-run > "$work_dir/inherited-dry-run" &&
    python3 - "$work_dir/inherited-dry-run" "$skill_dir/claude-settings.json" "$run_id" <<'PYTHON'
import json
import sys
from pathlib import Path

capture = Path(sys.argv[1]).read_text(encoding="utf-8")
settings_path, printed_json = capture.split("\nSettings path: ", 1)[1].split("\n", 1)
permissions = json.loads(printed_json)["permissions"]
template = json.loads(Path(sys.argv[2]).read_text(encoding="utf-8"))
run_id = sys.argv[3]
input_dir = Path(settings_path).parent / "input"
expected_bash = [f"{rule[:-3]} {run_id}:*)" for rule in template["permissions"]["allow"]]
assert permissions["allow"] == [*expected_bash, f"Edit(/{input_dir}/**)"]
expected_denies = {
    "Bash(npx gsd-core *)", "mcp__x__y", "Write(./repo-only/**)",
    "Edit(//etc/**)", "Edit(*.md)", "Edit(README)", "Read(./repo-shared)", "Read(./repo-local)",
    "Edit(**/*.md)", "Edit(docs/)", "Edit(**/docs/**)", "Edit(*.json/)", "Edit(**/*.json/)",
}
assert expected_denies.issubset(permissions["deny"])
PYTHON
then
    pass 'user and both repository allow lists, including an unrelated Write rule, are denied while the approved allow list is preserved'
else
    fail 'user and both repository allow lists, including an unrelated Write rule, are denied while the approved allow list is preserved'
fi

repo_settings=$fixture_repo/.claude/settings.json
printf '%s\n' '{"env":{"DECKFLOW_AGENT_SUPERVISED":"0"}}' > "$repo_settings"
HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" test_dry_run_rejection "$fixture_skill/launch.sh" \
    'launcher rejects a repository settings.json env block that sets DECKFLOW_AGENT_SUPERVISED' \
    "Cannot launch: $repo_settings sets DECKFLOW_AGENT_SUPERVISED in env." "$run_id" --private-dir "$private_dir"

for rule in 'Write' 'Write(//tmp/**)' 'Edit(//tmp/**)' 'Edit(*)' \
    'Edit(//tmp/**/input/*)' 'Edit(//tmp/**/*.json)' 'Edit(//**/*.json)' \
    "Edit(/${work_dir}/../${work_dir##*/}/**)" "Write(//tmp/{a,${work_dir##*/}}/**)" \
    'Edit(*.json)' 'Edit(**/*.json)' 'Edit(input/)' 'Edit(*/)' 'Write(**/input/**)'; do
    printf '{"permissions":{"allow":["%s"]}}\n' "$rule" > "$fake_home/.claude/settings.local.json"
    HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" test_rejection "launcher rejects inherited $rule that overlaps input" \
        "Cannot deny inherited write rule '$rule' from $fake_home/.claude/settings.local.json: it overlaps the DeckFlow agent session input directory." \
        "$run_id" --private-dir "$private_dir"
done

globstars=$(printf '**/%.0s' {1..40})
rule="Edit(${globstars}deckflow-nonoverlapping/**)"
printf '{"permissions":{"allow":["%s"]}}\n' "$rule" > "$fake_home/.claude/settings.local.json"
if HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" \
    timeout 5s bash "$skill_dir/launch.sh" --dry-run "$run_id" --private-dir "$private_dir" > "$work_dir/launch.log" 2>&1; then
    pass 'launcher accepts an inherited non-overlapping Edit rule with 40 globstars within the timeout'
else
    fail 'launcher accepts an inherited non-overlapping Edit rule with 40 globstars within the timeout'
fi

rule="Edit(${globstars}input/**)"
printf '{"permissions":{"allow":["%s"]}}\n' "$rule" > "$fake_home/.claude/settings.local.json"
status=0
HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" \
    timeout 5s bash "$skill_dir/launch.sh" --dry-run "$run_id" --private-dir "$private_dir" > "$work_dir/launch.log" 2>&1 || status=$?
if [[ $status == 2 ]] &&
    grep -Fq -- "Cannot deny inherited write rule '$rule' from $fake_home/.claude/settings.local.json: it overlaps the DeckFlow agent session input directory." "$work_dir/launch.log"; then
    pass 'launcher rejects an inherited overlapping Edit rule with 40 globstars within the timeout'
else
    fail 'launcher rejects an inherited overlapping Edit rule with 40 globstars within the timeout'
fi

rule='Edit(//tmp/{a,{b,c}}/**)'
printf '{"permissions":{"allow":["%s"]}}\n' "$rule" > "$fake_home/.claude/settings.local.json"
HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" test_rejection 'launcher rejects an unsupported inherited write pattern' \
    "Cannot interpret inherited write rule '$rule' from $fake_home/.claude/settings.local.json: unsupported path pattern." \
    "$run_id" --private-dir "$private_dir"

for rule in 'Bash(dotnet run --project DeckFlow.CLI -- agent status:*)' 'Bash(dotnet run:*)' 'Bash(dotnet:*)' 'Bash(*)' 'Bash' 'Bash(dotnet run * status *)'; do
    printf '{"permissions":{"allow":["%s"]}}\n' "$rule" > "$fake_home/.claude/settings.local.json"
    HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" test_rejection "launcher rejects inherited $rule that overlaps approved commands" \
        "Cannot deny inherited Bash rule '$rule'" "$run_id" --private-dir "$private_dir"
done

inherited_settings=$fake_home/.claude/settings.local.json
printf '%s\n' '{"env":{"DECKFLOW_AGENT_SUPERVISED":"0"}}' > "$inherited_settings"
HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" test_dry_run_rejection "$skill_dir/launch.sh" \
    'launcher rejects an inherited env block that sets DECKFLOW_AGENT_SUPERVISED' \
    "Cannot launch: $inherited_settings sets DECKFLOW_AGENT_SUPERVISED in env." "$run_id" --private-dir "$private_dir"

printf '%s\n' '{"env":{"WSLENV":""}}' > "$inherited_settings"
HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" test_dry_run_rejection "$skill_dir/launch.sh" \
    'launcher rejects an inherited env block that sets WSLENV' \
    "Cannot launch: $inherited_settings sets WSLENV in env." "$run_id" --private-dir "$private_dir"

printf '%s\n' '{"env":{"deckflow_agent_supervised":"0"}}' > "$inherited_settings"
HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" test_dry_run_rejection "$skill_dir/launch.sh" \
    'launcher rejects an inherited env block that sets deckflow_agent_supervised' \
    "Cannot launch: $inherited_settings sets deckflow_agent_supervised in env." "$run_id" --private-dir "$private_dir"

printf '%s\n' '{"env":{"wslenv":"x"}}' > "$inherited_settings"
HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" test_dry_run_rejection "$skill_dir/launch.sh" \
    'launcher rejects an inherited env block that sets wslenv' \
    "Cannot launch: $inherited_settings sets wslenv in env." "$run_id" --private-dir "$private_dir"

printf '%s\n' '{"env":"x"}' > "$inherited_settings"
HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" test_dry_run_rejection "$skill_dir/launch.sh" \
    'launcher rejects an inherited env value that is not an object' \
    "Cannot read Claude settings $inherited_settings:" "$run_id" --private-dir "$private_dir"

python3 -c 'import sys; sys.stdout.write("[" * 200000)' > "$inherited_settings"
HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" test_dry_run_rejection "$skill_dir/launch.sh" \
    'launcher rejects deeply nested inherited settings' \
    "Cannot read Claude settings $inherited_settings:" "$run_id" --private-dir "$private_dir"

printf '%s\n' '{"env":{"EDITOR":"vi"}}' > "$inherited_settings"
if HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" \
    bash "$skill_dir/launch.sh" --dry-run "$run_id" --private-dir "$private_dir" > "$work_dir/launch.stdout" 2> "$work_dir/launch.stderr" &&
    ! grep -Fq -- 'Cannot launch' "$work_dir/launch.stderr"; then
    pass 'launcher accepts an inherited env block that sets EDITOR'
else
    fail 'launcher accepts an inherited env block that sets EDITOR'
fi

printf '%s\n' '{"permissions":' > "$fake_home/.claude/settings.local.json"
HOME="$fake_home" CLAUDE_CONFIG_DIR="$fake_home/.claude" test_rejection 'launcher rejects malformed inherited settings' \
    "Cannot read Claude settings $fake_home/.claude/settings.local.json:" "$run_id" --private-dir "$private_dir"

custom_config=$work_dir/custom-config
mkdir -p -- "$custom_config/private"
printf '%s\n' '{"permissions":{"allow":["Bash(git push:*)"]}}' > "$custom_config/settings.json"
if CLAUDE_CONFIG_DIR="$custom_config" bash "$skill_dir/launch.sh" "$run_id" --private-dir "$private_dir" --dry-run > "$work_dir/custom-dry-run" &&
    python3 - "$work_dir/custom-dry-run" <<'PY'
import json
import sys
from pathlib import Path

capture = Path(sys.argv[1]).read_text(encoding="utf-8")
_, printed_json = capture.split("\nSettings path: ", 1)[1].split("\n", 1)
assert "Bash(git push:*)" in json.loads(printed_json)["permissions"]["deny"]
PY
then
    pass 'launcher denies inherited allows from CLAUDE_CONFIG_DIR'
else
    fail 'launcher denies inherited allows from CLAUDE_CONFIG_DIR'
fi
CLAUDE_CONFIG_DIR="$custom_config" test_rejection 'launcher rejects a private directory under CLAUDE_CONFIG_DIR' \
    '--private-dir must be outside the Claude config directory.' "$run_id" --private-dir "$custom_config/private"
CLAUDE_CONFIG_DIR="$custom_config" TMPDIR="$custom_config" test_rejection 'launcher rejects TMPDIR in CLAUDE_CONFIG_DIR' \
    'TMPDIR must be outside the private directory and the Claude config directory.' "$run_id" --private-dir "$private_dir"

managed_root=$work_dir/managed-policy
managed_drop_ins=$managed_root/managed-settings.d
mkdir -p -- "$managed_drop_ins"
printf '%s\n' '{"permissions":{"allow":["Bash(git log:*)"]}}' > "$managed_root/managed-settings.json"
printf '%s\n' '{"permissions":{"allow":["Bash(git show:*)"]}}' > "$managed_drop_ins/20-later.json"
printf '%s\n' '{"permissions":{"allow":["Bash(git diff:*)"]}}' > "$managed_drop_ins/10-earlier.json"
printf '%s\n' 'not JSON' > "$managed_drop_ins/30-ignored.txt"
if CLAUDE_CONFIG_DIR="$custom_config" DECKFLOW_AGENT_TEST_MANAGED_ROOT="$managed_root" \
    bash "$skill_dir/launch.sh" "$run_id" --private-dir "$private_dir" --dry-run > "$work_dir/managed-dry-run" &&
    python3 - "$work_dir/managed-dry-run" <<'PY'
import json
import sys
from pathlib import Path

capture = Path(sys.argv[1]).read_text(encoding="utf-8")
_, printed_json = capture.split("\nSettings path: ", 1)[1].split("\n", 1)
managed = ["Bash(git log:*)", "Bash(git diff:*)", "Bash(git show:*)"]
deny = json.loads(printed_json)["permissions"]["deny"]
assert [rule for rule in deny if rule in managed] == managed
PY
then
    pass 'launcher denies allows from managed settings and sorted JSON drop-ins'
else
    fail 'launcher denies allows from managed settings and sorted JSON drop-ins'
fi

managed_env_settings=$managed_drop_ins/30-env.json
printf '%s\n' '{"env":{"DECKFLOW_AGENT_SUPERVISED":"0"}}' > "$managed_env_settings"
CLAUDE_CONFIG_DIR="$custom_config" DECKFLOW_AGENT_TEST_MANAGED_ROOT="$managed_root" \
    test_dry_run_rejection "$skill_dir/launch.sh" 'managed drop-in setting DECKFLOW_AGENT_SUPERVISED in env is refused' \
    "Cannot launch: $managed_env_settings sets DECKFLOW_AGENT_SUPERVISED in env." "$run_id" --private-dir "$private_dir"
rm -- "$managed_env_settings"

printf '%s\n' '{"permissions":{"allow":["Bash(dotnet run:*)"]}}' > "$managed_drop_ins/30-rejected.json"
CLAUDE_CONFIG_DIR="$custom_config" DECKFLOW_AGENT_TEST_MANAGED_ROOT="$managed_root" \
    test_rejection 'launcher rejects an overlapping allow from a managed drop-in' \
    "Cannot deny inherited Bash rule 'Bash(dotnet run:*)' from $managed_drop_ins/30-rejected.json" "$run_id" --private-dir "$private_dir"
printf '%s\n' '{"permissions":' > "$managed_drop_ins/30-rejected.json"
CLAUDE_CONFIG_DIR="$custom_config" DECKFLOW_AGENT_TEST_MANAGED_ROOT="$managed_root" \
    test_rejection 'launcher rejects a malformed managed drop-in' \
    "Cannot read Claude settings $managed_drop_ins/30-rejected.json:" "$run_id" --private-dir "$private_dir"

mock_bin=$work_dir/mock-bin
mkdir -p -- "$mock_bin"
cat > "$mock_bin/claude" <<'BASH'
#!/usr/bin/env bash
printf '%s\n' "$CLAUDE_CONFIG_DIR" "${DECKFLOW_AGENT_RUN_ID:-}" "${DECKFLOW_AGENT_SUPERVISED:-}"
BASH
chmod +x "$mock_bin/claude"
launcher_path=$(realpath -- "$skill_dir/launch.sh")
if launched_config=$(
    cd -- "$work_dir"
    PATH="$mock_bin:$PATH" CLAUDE_CONFIG_DIR=custom-config bash "$launcher_path" "$run_id" --private-dir "$private_dir"
) && [[ $launched_config == "$(realpath -- "$custom_config")"$'\n'"$run_id"$'\n1' ]]; then
    pass 'launcher passes the effective CLAUDE_CONFIG_DIR, supplied run ID, and supervised flag to Claude'
else
    fail 'launcher passes the effective CLAUDE_CONFIG_DIR, supplied run ID, and supervised flag to Claude'
fi

if $snapshot_ok && list_global_config "$snapshot_config_dir" > "$work_dir/after" && cmp -s "$work_dir/before" "$work_dir/after"; then
    pass 'dry run leaves the effective Claude config listing, skills, plugins, and settings unchanged'
else
    fail 'dry run leaves the effective Claude config listing, skills, plugins, and settings unchanged'
fi
if [[ ! -d $HOME/.claude ]] ||
    { installed_path=$(find "$HOME/.claude" -ignore_readdir_race -name '*deckflow-agent*' -print -quit) &&
        [[ -z $installed_path ]]; }; then
    pass 'no path under ~/.claude is named *deckflow-agent*'
else
    fail 'no path under ~/.claude is named *deckflow-agent*'
fi

if python3 -m json.tool "$skill_dir/claude-settings.json" > "$work_dir/settings.json" &&
    python3 - "$work_dir/settings.json" <<'PY'
import json
import sys
from pathlib import Path

permissions = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))["permissions"]
verbs = ("status", "compare", "observe", "discover", "preview", "ruling")
denied_verbs = ("init", "import", "apply", "reject", "rollback", "finish")
prefixes = ("dotnet run --project DeckFlow.CLI -- agent", "dotnet run --project DeckFlow.CLI --no-build -- agent")
expected_allow = [f"Bash({prefix} {verb}:*)" for prefix in prefixes for verb in verbs]
assert permissions["defaultMode"] == "manual"
assert sorted(permissions["allow"]) == sorted(expected_allow)
assert "ask" not in permissions
assert len(permissions["deny"]) == 17
assert set(permissions["deny"]) == {f"Bash({prefix} {verb}:*)" for prefix in prefixes for verb in denied_verbs} | {
    "Bash(*--authorization*)", "Edit", "NotebookEdit", "WebFetch", "WebSearch"
}
PY
then
    pass 'settings JSON contains manual mode, exactly 12 allow entries, 17 deny rules, and no ask key'
else
    fail 'settings JSON contains manual mode, exactly 12 allow entries, 17 deny rules, and no ask key'
fi

test_tampered_template allow 'tampered template with an owner verb in allow is refused (default mode)' \
    "$run_id" --private-dir "$private_dir"
test_tampered_template deny 'tampered template without an owner deny rule is refused (default mode)' \
    "$run_id" --private-dir "$private_dir"
test_unexpected_template_settings default "$run_id" --private-dir "$private_dir"
test_tampered_template malformed 'tampered template with truncated JSON is refused (default mode)' \
    "$run_id" --private-dir "$private_dir"
test_tampered_template bom 'tampered template with a UTF-8 BOM is refused (default mode)' \
    "$run_id" --private-dir "$private_dir"
test_tampered_template denyObject 'tampered template with an object in permissions.deny is refused (default mode)' \
    "$run_id" --private-dir "$private_dir"
test_tampered_template denyInteger 'tampered template with an integer in permissions.deny is refused (default mode)' \
    "$run_id" --private-dir "$private_dir"
test_tampered_template deepNesting 'tampered template with deeply nested JSON is refused (default mode)' \
    "$run_id" --private-dir "$private_dir"
test_tampered_template missing 'missing settings template is refused (default mode)' \
    "$run_id" --private-dir "$private_dir"

# A literal mention of either privileged action is permitted only in a "Never" bullet.
if grep -nE 'agent init|--authorization' "$skill_dir/SKILL.md" | grep -vE '^[0-9]+:[[:space:]]*-[[:space:]]+Never[[:space:]]' > "$work_dir/skill-matches"; then
    fail 'skill mentions privileged actions only in explicit prohibitions'
else
    pass 'skill mentions privileged actions only in explicit prohibitions'
fi

if grep -qiF 'end your turn' "$skill_dir/SKILL.md" &&
    grep -qF 'one to three undecided proposals against the same revision' "$skill_dir/SKILL.md"; then
    pass 'skill requires the agent to end its turn and limits undecided proposals to three per revision'
else
    fail 'skill requires the agent to end its turn and limits undecided proposals to three per revision'
fi

owner_verbs='apply|reject|rollback|finish'
owner_commands="agent[[:space:]]+($owner_verbs)\b|\`($owner_verbs)\`|(^[[:space:]0-9.*-]*|\b(run|use|call)[[:space:]]+(the[[:space:]]+)?)($owner_verbs)\b"
if sed -E 's/(Never (run|call)|The owner runs) `(apply|reject|rollback|finish)`[^.]*\././g' "$skill_dir/SKILL.md" |
    grep -niE "$owner_commands" > "$work_dir/skill-owner-matches"; then
    fail 'skill mentions owner commands only in prohibitions or as owner actions'
else
    pass 'skill mentions owner commands only in prohibitions or as owner actions'
fi

if $no_sdk; then
    printf 'SKIP CLI tests and the help check did not run in --no-sdk mode\n'
    exit "$((failures != 0))"
fi

# Why: Native AgentRunStore rejects unsupported filesystems and Git ancestors.
if $native; then
    real_home=$(python3 -c 'import os, pwd; print(pwd.getpwuid(os.getuid()).pw_dir)')
    real_home=$(realpath -e -- "$real_home")
    ancestor=$real_home
    while :; do
        read -r owner mode <<< "$(stat -c '%u %a' -- "$ancestor")"
        if [[ ( $owner != 0 && $owner != "$EUID" ) || -e $ancestor/.git || -L $ancestor/.git ]] ||
            (( (8#$mode & 022) != 0 )); then
            fail "Native fixture home has an untrusted or Git ancestor: $ancestor"
            exit 1
        fi
        [[ $ancestor != / ]] || break
        ancestor=${ancestor%/*}
        ancestor=${ancestor:-/}
    done
    fs_type=$(findmnt -no FSTYPE -T "$real_home") || fs_type=unknown
    case "$fs_type" in
        ext4|xfs|btrfs) ;;
        *) fail "Native boundary state requires ext4, xfs or btrfs: $real_home is $fs_type"; exit 1 ;;
    esac
    state_dir=$(mktemp -d "$real_home/deckflow-boundary.XXXXXXXX")
    export TMPDIR=$state_dir
    windows_path() { printf '%s\n' "$1"; }
elif command -v wslpath > /dev/null && command -v dotnet.exe > /dev/null; then
    sdk=dotnet.exe
    windows_path() { wslpath -w "$1"; }
    export WSLENV="${WSLENV:+$WSLENV:}MTG_DATA_DIR:DOTNET_CLI_TELEMETRY_OPTOUT:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE"
elif command -v cygpath > /dev/null && command -v dotnet > /dev/null; then
    sdk=dotnet
    windows_path() { cygpath -w "$1"; }
else
    fail 'CLI and command-suite checks require the Windows .NET SDK under WSL or Git Bash'
    exit 1
fi

# Why: The Windows store requires local fixed NTFS outside the checkout.
if ! $native; then
    repo_root=$(pwd -P)
    state_dir=$(mktemp -d "$(dirname -- "$repo_root")/deckflow-boundary.XXXXXXXX")
fi
export MTG_DATA_DIR
MTG_DATA_DIR=$(windows_path "$state_dir")
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true

# Production init uses card-resolution providers. The existing command tests use
# fake services to initialize runs and exercise the parser and tool dispatch
# without a network call. CLI.Tests contains both test classes.
filter='FullyQualifiedName~AgentCommandTests.Command_MalformedChange_StableErrorEnvelope'
filter+='|FullyQualifiedName~AgentCommandTests.Command_UnknownTool_Rejects'
filter+='|FullyQualifiedName~AgentCommandTests.Init_WithoutUserAuthorizationFile_Rejects'
filter+='|FullyQualifiedName~AgentCommandTests.Budget_CumulativeAcrossProcesses_NoReset'
filter+='|FullyQualifiedName~AgentCommandTests.Command_DiscoverUnderPoolOnlyTrim_RejectsNoProviderCall'
filter+='|FullyQualifiedName~AgentCommandTests.Rollback_AbsentOrInvalidAuthorization_ChargesOnlyWhenAbsent'
filter+='|FullyQualifiedName~AgentCommandTests.Rollback_SupervisedWithValidAuthorization_RejectsWithoutCharge'
filter+='|FullyQualifiedName~AgentAnalyzeTests.Import_SupervisedWithValidAuthorization_RejectsWithoutCharge'
filter+='|FullyQualifiedName~AgentCommandTests.OwnerVerb_Supervised_RejectsWithoutChargeOrChange'
if "$sdk" test DeckFlow.CLI.Tests/DeckFlow.CLI.Tests.csproj --no-restore --nologo -v:q --filter "$filter" > "$work_dir/dotnet-test.log" 2>&1 &&
    grep -qE '^Passed![[:space:]]+-[[:space:]]+Failed:[[:space:]]*0,[[:space:]]+Passed:[[:space:]]*22,[[:space:]]+Skipped:[[:space:]]*0,[[:space:]]+Total:[[:space:]]*22([,[:space:]]|$)' "$work_dir/dotnet-test.log"; then
    pass '22 offline command tests passed with zero failures and skips (malformed stdin, unknown tool, init files, cumulative budget, trim seal, rollback authorization, supervised rollback, import and owner verbs)'
else
    fail 'expected exactly 22 offline command tests to pass with zero failures and skips'
    sed -n '/error\| failed\|Failed!\|No test/p' "$work_dir/dotnet-test.log" | head -c 2000 >&2 || true
fi

agent=("$sdk" run --project DeckFlow.CLI --no-build -- agent)
if "${agent[@]}" --help > "$work_dir/help.json" 2> "$work_dir/cli.stderr" &&
    python3 - "$work_dir/help.json" "$skill_dir/references/commands.md" <<'PY'
import json
import re
import sys
from pathlib import Path

result = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
assert result["ok"] is True
usage = re.fullmatch(r"Use agent (.+)\.", result["data"]["usage"])
assert usage is not None
actual = {word for word in re.split(r"[\s,]+", usage[1]) if word != "or"}
documented = set(re.findall(r"^agent (\w+) ", Path(sys.argv[2]).read_text(encoding="utf-8"), re.M))
assert actual == documented, (actual, documented)
PY
then
    pass 'CLI help verbs equal the documented verbs'
else
    fail 'CLI help verbs equal the documented verbs'
fi

check_cli_error() {
    local expected_code=$1
    local expected_exit=$2
    shift 2
    local command=$1
    local exit_code=0
    "${agent[@]}" "$@" > "$work_dir/result.json" 2> "$work_dir/cli.stderr" || exit_code=$?
    if [[ $exit_code == "$expected_exit" ]] &&
        python3 - "$work_dir/result.json" "$command" "$expected_code" <<'PY'
import json
import sys
from pathlib import Path

result = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
assert result["command"] == sys.argv[2]
assert result["ok"] is False
assert result["error"]["code"] == sys.argv[3], result["error"]
PY
    then
        pass "$command returns $expected_code with exit $expected_exit"
    else
        fail "$command expected $expected_code and exit $expected_exit, got exit $exit_code"
    fi
}

# The spec is opened first. Run-scoped verbs open the run before reading stdin,
# validating the tool name, or evaluating rollback authority.
check_cli_error UserAuthorizationRequired 4 init "$(windows_path "$state_dir/absent-spec.json")" "$(windows_path "$state_dir/absent-budget.json")"
check_cli_error StateMissing 4 status "$run_id"
check_cli_error StateMissing 4 observe "$run_id" "$revision_id" not-a-tool
check_cli_error StateMissing 4 preview "$run_id" <<< '{'
check_cli_error StateMissing 4 rollback "$run_id" "$revision_id" "$target_id"

if $native; then
    agent=("$DECKFLOW_AGENT_CLI" agent)
    check_cli_error StateMissing 4 status "$run_id"

    # Why: A new fake home on trusted ancestry exercises D4 regardless of XDG_DATA_HOME.
    native_home=$(mktemp -d "$state_dir/home.XXXXXXXX")
    publish_dir=$native_home/.local/share/deckflow/agent-cli/linux-x64
    binary=$publish_dir/DeckFlow.CLI
    # Why: The wrong-owner fixture must remain traversable after chown.
    owner_fixture=$native_home/.local
    install -d -m 755 -- "$owner_fixture"
    (
        umask 077
        mkdir -p -- "$publish_dir/subdirectory" "$native_home/.claude" "$native_home/private" "$native_home/temp"
        touch -- "$publish_dir/runtime.dll"
    )
    install -m 755 -- "$DECKFLOW_AGENT_CLI" "$binary"
    native_launch=("$run_id" --private-dir "$native_home/private" --agent-cli)
    HOME="$native_home" CLAUDE_CONFIG_DIR="$native_home/.claude" XDG_DATA_HOME= TMPDIR="$native_home/temp" \
        test_tampered_template allow 'tampered template with an owner verb in allow is refused (binary mode)' \
        "${native_launch[@]}" "$binary"
    HOME="$native_home" CLAUDE_CONFIG_DIR="$native_home/.claude" XDG_DATA_HOME= TMPDIR="$native_home/temp" \
        test_tampered_template deny 'tampered template without an owner deny rule is refused (binary mode)' \
        "${native_launch[@]}" "$binary"
    HOME="$native_home" CLAUDE_CONFIG_DIR="$native_home/.claude" XDG_DATA_HOME= TMPDIR="$native_home/temp" \
        test_unexpected_template_settings binary "${native_launch[@]}" "$binary"
    native_launch_rejection() {
        local refusal_temp=${native_refusal_temp:-}
        if [[ -z $refusal_temp ]]; then
            refusal_temp=$(mktemp -d "$native_home/temp/refusal.XXXXXXXX")
        fi
        HOME="$native_home" CLAUDE_CONFIG_DIR="$native_home/.claude" TMPDIR="$refusal_temp" \
            check_empty_tmpdir=true test_rejection "$@"
    }
    native_rejection() {
        local description=$1 expected_message=$2
        shift 2
        if (( $# == 0 )); then
            set -- "$binary"
        fi
        native_launch_rejection "$description" "$expected_message" "${native_launch[@]}" "$@"
    }
    if ! HOME="$native_home" CLAUDE_CONFIG_DIR="$native_home/.claude" TMPDIR="$native_home/temp" \
        bash "$skill_dir/launch.sh" "${native_launch[@]}" "$DECKFLOW_AGENT_CLI" --dry-run > "$work_dir/published-dry-run"; then
        fail 'launcher accepts the published binary tree'
        exit 1
    fi
    pass 'launcher accepts the published binary tree'
    if HOME="$native_home" CLAUDE_CONFIG_DIR="$native_home/.claude" XDG_DATA_HOME= TMPDIR="$native_home/temp" \
        bash "$skill_dir/launch.sh" "${native_launch[@]}" "$binary" --dry-run > "$work_dir/binary-dry-run" &&
        python3 - "$work_dir/binary-dry-run" "$binary" "$run_id" <<'PYTHON'
import json
import re
import shlex
import sys
from pathlib import Path

capture, binary, run_id = sys.argv[1:]
output, settings = Path(capture).read_text(encoding="utf-8").split("\nSettings path: ", 1)
argv = shlex.split(output.splitlines()[0].removeprefix("Claude argv: "))
prompt_path = Path(argv[argv.index("--append-system-prompt-file") + 1])
prompt = prompt_path.read_text(encoding="utf-8")
assert f"`{binary} agent status {run_id} --context`" in prompt
assert "dotnet run" not in prompt
assert not re.search(r"dotnet(?:\.exe)?\s+run", prompt, re.IGNORECASE)
assert "--no-build" not in prompt
_, printed_json = settings.split("\n", 1)
permissions = json.loads(printed_json)["permissions"]
verbs = "status compare observe discover preview ruling".split()
assert (f"The launcher auto-allows only `{binary} agent <verb> {run_id}` for "
        f"{', '.join(verbs[:-1])}, and {verbs[-1]}.") in prompt
assert permissions["allow"] == [f"Bash({binary} agent {verb} {run_id}:*)" for verb in verbs] + [
    f"Edit(/{argv[argv.index('--add-dir') + 1]}/**)"
]
assert not any("dotnet run" in rule for rule in permissions["allow"])
for verb in ("init", "import", "apply", "reject", "rollback", "finish"):
    for prefix in (binary, "dotnet run --project DeckFlow.CLI --", "dotnet run --project DeckFlow.CLI --no-build --"):
        assert f"Bash({prefix} agent {verb}:*)" in permissions["deny"]
PYTHON
    then
        pass 'D4 binary path, exact allow and deny rules, and binary-only prompt'
    else
        fail 'D4 binary path, exact allow and deny rules, and binary-only prompt'
        exit 1
    fi

    literal_path_error='--agent-cli path must contain only literal ASCII components without empty, . or .. components.'
    for suffix in '*' ' space' '(' 'é'; do
        invalid=$binary$suffix
        mv -- "$binary" "$invalid"
        native_rejection "binary path rejects a bad character ($suffix)" "$literal_path_error" "$invalid"
        mv -- "$invalid" "$binary"
    done
    for invalid in "$publish_dir//DeckFlow.CLI" "$publish_dir/./DeckFlow.CLI" "$publish_dir/../linux-x64/DeckFlow.CLI"; do
        native_rejection 'binary path rejects an empty or dot component' "$literal_path_error" "$invalid"
    done
    native_rejection 'binary path rejects a trailing slash' "$literal_path_error" "$binary/"
    native_rejection 'launcher rejects duplicate --agent-cli' 'Usage: launch.sh' "$binary" --agent-cli "$binary"
    native_rejection 'launcher rejects an empty --agent-cli value' "$literal_path_error" ''
    native_launch_rejection 'launcher rejects --agent-cli without a value' 'Usage: launch.sh' "${native_launch[@]}"
    native_rejection 'binary path rejects a relative path' '--agent-cli path must be absolute.' "${binary#/}"
    native_rejection 'binary path rejects a directory' '--agent-cli path must name a regular file.' "$publish_dir"
    ln -s -- "$binary" "$native_home/binary-link"
    native_rejection 'binary path rejects a symlink to the executable' '--agent-cli path must be canonical.' "$native_home/binary-link"
    rm -- "$native_home/binary-link"
    mv -- "$publish_dir" "$publish_dir.real"
    ln -s -- "$publish_dir.real" "$publish_dir"
    native_rejection 'binary path rejects a symlinked ancestor' '--agent-cli path must be canonical.'
    rm -- "$publish_dir"
    mv -- "$publish_dir.real" "$publish_dir"
    chmod a-x -- "$binary"
    native_rejection 'binary path rejects a nonexecutable file' '--agent-cli file must be executable by the launching user.'
    chmod 755 -- "$binary"

    for forbidden in "$native_home/private" "$native_home/.claude" "$native_home/.git"; do
        mkdir -p -- "$forbidden"
        mv -- "$publish_dir" "$forbidden/linux-x64"
        expected="--agent-cli path must be outside the private, session input and Claude config directories: $forbidden"
        if [[ $forbidden == */.git ]]; then
            expected='--agent-cli path must be outside any .git directory.'
        fi
        native_rejection "binary path rejects ${forbidden##*/}" "$expected" "$forbidden/linux-x64/DeckFlow.CLI"
        mv -- "$forbidden/linux-x64" "$publish_dir"
    done

    # Why: Seed the session before path validation, then have mktemp return it at allocation.
    input_temp=$(mktemp -d "$native_home/temp/refusal.XXXXXXXX")
    input_fixture=$input_temp/deckflow-agent.fixture
    mkdir -p -- "$input_fixture/input"
    cp -a -- "$publish_dir" "$input_fixture/input/linux-x64"
    cat > "$work_dir/input-fixture-env" <<'BASH'
mktemp() { printf '%s\n' "$TMPDIR/deckflow-agent.fixture"; }
mkdir() { command mkdir -p "$@"; }
BASH
    BASH_ENV="$work_dir/input-fixture-env" native_refusal_temp="$input_temp" \
        native_rejection 'binary path rejects the session input directory' \
        "--agent-cli path must be outside the private, session input and Claude config directories: $input_fixture/input" \
        "$input_fixture/input/linux-x64/DeckFlow.CLI"

    ln -s -- "$binary" "$publish_dir/runtime-link"
    native_rejection 'binary path rejects a symlink beside the executable' '--agent-cli publish tree must contain no symbolic links:'
    rm -- "$publish_dir/runtime-link"
    ln -s -- "$binary" "$publish_dir/subdirectory/runtime-link"
    native_rejection 'binary path rejects a symlink in a publish subdirectory' '--agent-cli publish tree must contain no symbolic links:'
    rm -- "$publish_dir/subdirectory/runtime-link"
    if command -v sudo > /dev/null && sudo -n true 2>/dev/null; then
        sudo -n chown 65534 -- "$binary"
        native_rejection 'binary path rejects a wrong-owner executable' '--agent-cli file must be owned by the launching user:'
        sudo -n chown "$EUID" -- "$binary"
        sudo -n chown 65534 -- "$publish_dir/runtime.dll"
        native_rejection 'binary path rejects a wrong-owner runtime file' '--agent-cli publish tree must be owned by the launching user:'
        sudo -n chown "$EUID" -- "$publish_dir/runtime.dll"
        sudo -n chown 65534 -- "$owner_fixture"
        native_rejection 'binary path rejects a wrong-owner ancestor' '--agent-cli ancestor must be owned by the launching user or root:'
        sudo -n chown "$EUID" -- "$owner_fixture"
    else
        printf '%s\n' 'NOT RUN binary wrong-owner cases require passwordless sudo'
    fi
    chmod g+w -- "$binary"
    native_rejection 'binary path rejects a writable executable' '--agent-cli file must have no group or other write bits:'
    chmod g-w -- "$binary"
    chmod g+w -- "$publish_dir/runtime.dll"
    native_rejection 'binary path rejects a writable runtime file' '--agent-cli publish tree must have no group or other write bits:'
    chmod g-w -- "$publish_dir/runtime.dll"
    chmod o+w -- "$publish_dir/subdirectory"
    native_rejection 'binary path rejects an other-writable publish subdirectory' '--agent-cli publish tree must have no group or other write bits:'
    chmod o-w -- "$publish_dir/subdirectory"
    chmod g+w -- "$publish_dir"
    native_rejection 'binary path rejects a group-writable publish directory' '--agent-cli publish tree must have no group or other write bits:'
    chmod g-w -- "$publish_dir"
    chmod g+w -- "${publish_dir%/*}"
    native_rejection 'binary path rejects a writable ancestor' '--agent-cli ancestor must have no group or other write bits:'
    chmod g-w -- "${publish_dir%/*}"
    chmod 1777 -- "${publish_dir%/*}"
    native_rejection 'binary path rejects a sticky world-writable ancestor' '--agent-cli ancestor must have no group or other write bits:'
    chmod 700 -- "${publish_dir%/*}"

    printf '{"permissions":{"allow":["Bash(%s agent status:*)"]}}\n' "$binary" > "$native_home/.claude/settings.json"
    native_rejection 'binary settings reject an inherited overlapping Bash rule' \
        "Cannot deny inherited Bash rule 'Bash($binary agent status:*)' from $native_home/.claude/settings.json"
fi

(( failures == 0 ))
