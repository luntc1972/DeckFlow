# DeckFlow runtime boundary

## User and model actions

The user launches the supervised session through `launch.sh`, runs `agent init` beforehand, writes and holds the run spec, budget, and authorization files outside the repository, performs authorized imports and rollbacks outside the supervised session. The model may use `status`, `compare`, `observe`, `discover` where permitted, `preview`, `apply`, `reject`, rollback without authorization, and `finish`. The generated prefixes auto-allow those verbs for the supplied run ID. The user reviews each call outside those prefixes and approves only permitted actions for that run.

## Session configuration

The checked-in [claude-settings.json](../claude-settings.json) is the permission template. It sets `permissions.defaultMode` to `manual`. Its eighteen default allow entries are `Bash(dotnet run --project DeckFlow.CLI -- agent <verb>:*)` and `Bash(dotnet run --project DeckFlow.CLI --no-build -- agent <verb>:*)` for each of `status`, `compare`, `observe`, `discover`, `preview`, `apply`, `reject`, `rollback`, and `finish`. There is no session ask rule. The deny list contains both corresponding prefixes for each of `init` and `import`, `Bash(*--authorization*)`, `Edit`, `NotebookEdit`, `WebFetch`, and `WebSearch`. For the session input directory, the launcher also denies `Edit(//absolute/input/path/.[cC][lL][aA][uU][dD][eE]/**)` and `Edit(//absolute/input/path/**/.[cC][lL][aA][uU][dD][eE]/**)` to protect Claude Code configuration at the root and at nested paths. The character classes cover every case spelling of `.claude`, including aliases on case-insensitive filesystems. Deny matches take precedence over allow matches. [Claude Code permission rule evaluation](https://code.claude.com/docs/en/permissions)

From the repository, run `bash agent-skills/deckflow-agent/launch.sh <runId> --private-dir <dir>`. The launcher checks the GUID and resolves the physical directory path. The private directory must exist and be outside both the repository and the effective Claude config directory. It must not contain the repository. `TMPDIR` (or `/tmp` by default) must be outside the repository, the private directory, and the effective Claude config directory. It writes settings to a private temporary session directory, inserts the validated run ID after the verb in each template allow rule, and adds a `Read(//absolute/path/**)` deny rule and a `Bash(*/absolute/path*)` deny rule for the resolved private directory. A double slash anchors the Read rule at the filesystem root. Runs without a key file can use private directories under `/mnt/<drive>/`. Under `/mnt/<drive>/`, the launcher emits the resolved path, its fully lowercase form, and the on-disk spelling when each directory component can be matched. It emits each distinct spelling once. Other mixed-case spellings can still evade these literal path rules on a case-insensitive volume. It rejects directory paths containing pattern characters that would change the meaning of the rules. [Claude Code path patterns](https://code.claude.com/docs/en/permissions#how-path-patterns-match)

For native Linux, launch with `--agent-cli <path>` after the private-directory
argument. Use a published executable that meets the
[launcher path rules](../../../docs/agent-deckbuilding.md#supervised-claude-code-session).
This mode replaces the template project allows with nine run-scoped prefixes
of the form `<path> agent <verb> <runId>` for status, compare, observe, discover,
preview, apply, reject, rollback, and finish. The launcher denies native
`init` and `import` invocations. Use the published executable path shown in the
session prompt. Without `--agent-cli`, the default project-based rules apply.

The launcher runs Claude from the repository root with `--settings <session-settings>`, `--permission-mode manual`, `--append-system-prompt-file <session-prompt>`, and `--add-dir <session input dir>`. The session input directory is the only directory the launcher adds. The captured `claude --help` lists `manual` and mentions the prompt-file flag among the explicit flags. Appending the skill text and run ID loads them only for this session, with no global install. The user’s existing credentials, global settings, and hooks still load. The permission-mode flag overrides the global `defaultMode` for this session. Plain `claude` skips the generated settings, mode override, and skill prompt. `--dry-run` prints the final argv and generated settings without starting Claude. The temporary directory remains available for inspection or removal after the command exits. Launch with the same data-directory environment used for initialization. The launcher inherits it. [Claude Code settings locations](https://code.claude.com/docs/en/settings)

Before launching Claude, the launcher reads `permissions.allow` from `settings.json` and `settings.local.json` under both `CLAUDE_CONFIG_DIR` (default `~/.claude`) and the repository’s `.claude` directory, plus the platform [managed settings](https://code.claude.com/docs/en/managed-settings) in `managed-settings.json` and `managed-settings.d/*.json`. It copies inherited allow entries outside the eighteen run-bound entries into the generated deny list. The launcher stops and names the inherited rule if converting it to a deny would overlap an approved Bash command or if an inherited `Write`, `Edit`, `MultiEdit`, or `NotebookEdit` rule overlaps the session input directory. The write overlap check treats slash-free patterns, directory basenames ending in `/`, and patterns beginning with `**/` as matches at any depth. A trailing slash in those unanchored patterns limits matches to directories. It also stops if an inherited write rule uses unsupported path syntax. Missing files are allowed. Malformed or unreadable settings stop the launcher before it starts Claude. The launcher never modifies global or project settings files. Claude’s built-in read-only commands, such as `echo`, can still run without a prompt.

The launcher creates an `input` subdirectory with mode 700 and adds the session rule `Edit(//absolute/session/path/input/**)`. The launcher exports that directory as `DECKFLOW_AGENT_INPUT_DIR`, forwards it through `WSLENV` as `DECKFLOW_AGENT_INPUT_DIR/p`, and shows it in the system prompt and dry-run output. This rule authorizes the Write tool only in that directory. Writes elsewhere follow manual permission mode and the effective deny rules. The Edit tool remains denied. Preview accepts a plain file name directly in the input directory, rejects symlinks and other reparse points, and limits JSON to 256 KiB.

The launcher exports `DECKFLOW_AGENT_RUN_ID`. The CLI rejects a different run ID before opening run state or charging budget. The launcher includes this variable in `WSLENV` for Windows child processes.

In a native Linux session, export `MTG_DATA_DIR` in the Linux shell before
launching. Use the same directory as init and follow the
[Linux run storage rules](../../../docs/agent-deckbuilding.md#native-linux-run-storage).
A WSL Windows-drive mount cannot hold the native run store.

Under WSL, use `WSLENV` to forward `MTG_DATA_DIR` to Windows `dotnet.exe`. Add `MTG_DATA_DIR` as a colon-separated entry in `WSLENV` to forward a path such as `/mnt/c/data` directly. The CLI converts it to a Windows drive path before validating the run root. The launcher also uses `WSLENV` to forward the session input directory and key file. Its `/p` entries support WSL-native locations.

## Production API key file

Store the production key in `<private-dir>/agent-api.key` as UTF-8 text, at most 4096 bytes. The launcher requires a regular file with no group or other permission bits. Use `chmod 600` on the file. On WSL, keep the private directory on a WSL-native filesystem (e.g. under `$HOME`) or a DrvFs mount with `metadata` enabled. Without `metadata`, DrvFs does not apply the Unix permission bits required by the launcher. The launcher rejects symlinks and refuses to start when `DECKFLOW_AGENT_API_KEY` is exported, even if it is empty. It gives the session the path via `DECKFLOW_AGENT_API_KEY_FILE` and uses `WSLENV` to translate the path for the Windows CLI. A dry run may display the path.

The generated settings deny `Bash(*DECKFLOW_AGENT_API_KEY*)` and `Bash(*agent-api.key*)` alongside the private-directory rules. Bash rules match command spelling. An obfuscated command that matches no deny rule and is auto-approved could still read the file. Supervision remains required.

## Supervised operation required

The permission configuration alone cannot enforce this boundary. Skill frontmatter `allowed-tools` is not a restriction. Bash rules match command spelling and a prefix match does not validate the meaning of flags, arguments, or stdin. A wrapper such as `bash -c` itself matches none of the launcher’s allow prefixes and requires manual approval unless a loaded deny rule blocks it. The wildcard deny for `--authorization` blocks matching command spellings. An environment-prefixed command can override `DECKFLOW_AGENT_SUPERVISED` or `DECKFLOW_AGENT_RUN_ID`, but it matches none of the allow prefixes and therefore falls to manual review. The launcher also exports `DECKFLOW_AGENT_SUPERVISED=1` and forwards it to Windows child processes through `WSLENV`. With that flag set, the CLI rejects the parsed authorization option for rollback and import before reading authorization files or import input, charging budget, or changing run state. A Read deny rule does not prevent Bash from reading a file. The user must keep manual permission mode and never use `bypassPermissions`, `acceptEdits`, `auto`, or `dontAsk`. Review every call outside the approved prefixes and decline any call that invokes a user-only action or accesses private input files. [Claude Code Bash permissions](https://code.claude.com/docs/en/permissions#what-a-bash-rule-matches)

Choose “Yes” for one-time approval because “Yes, don't ask again” may add allow rules to the repository’s `.claude/settings.local.json`, and the launcher converts newly saved rules to denies only on the next launch.

Claude Code can run built-in read-only commands such as `echo` without prompting in manual mode. The opt-in [live permission probe](../tests/live-permission-probe.sh) reruns representative allow and deny cases with the launcher-generated settings and reports cases without evidence as inconclusive. With `--permission-prompts none`, the deny cases show the tested calls are not auto-allowed, and only the `rollback --authorization` case demonstrates a deny rule overriding a matching allow. The probe's `claude -p` runs write transcripts to the effective Claude config directory's `projects/` folder.

The CLI provides these enforced checks. The tests are in `DeckFlow.Core.Tests/Agent/AgentCommandTests.cs`.

| CLI behavior | Test |
| --- | --- |
| Initialization rejects missing user run and budget files. These checks require inputs and do not authenticate who invoked the command. | `Init_WithoutUserAuthorizationFile_Rejects` |
| Budget use persists across command invocations. | `Budget_CumulativeAcrossProcesses_NoReset` |
| Original-pool-only trim rejects discovery before reservation or provider calls. | `Command_DiscoverUnderPoolOnlyTrim_RejectsNoProviderCall` |
| Rollback receives a budget exemption only with valid authorization for the run and target. | `Rollback_AbsentOrInvalidAuthorization_ChargesOnlyWhenAbsent` |

## Unsupported assurances

The launcher does not scan macOS MDM profiles, Windows registry policy, server-managed settings, the `--managed-settings` flag, or allow rules added mid-session. An allow from any of these sources can permit a tool call without a prompt.

User hooks still load. A hook that automatically approves a tool call can bypass manual prompting, so manual mode alone cannot guarantee that the user reviews every otherwise unapproved call.

Run initialization is a user-only action enforced by the Bash deny rules and user supervision. Perform operations using authorization files in a separate user session and keep those files in the private directory.
