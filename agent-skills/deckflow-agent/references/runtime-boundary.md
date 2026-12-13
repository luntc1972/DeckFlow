# DeckFlow runtime boundary

## User and model actions

The user launches the supervised session through `launch.sh`, runs `agent init` beforehand, writes and holds the run spec, budget, and rollback authorization files outside the repository, and is the only party who can invoke rollback with `--authorization`. The model may use `status`, `observe`, `discover` where permitted, `preview`, `apply`, `reject`, rollback without authorization, and `finish`. The approved verb prefixes are auto-allowed. The user reviews each call outside those prefixes and approves only permitted actions for the supplied run ID.

## Session configuration

The checked-in [claude-settings.json](../claude-settings.json) is the permission template. It sets `permissions.defaultMode` to `manual`. Its sixteen allow entries are `Bash(dotnet run --project DeckFlow.CLI -- agent <verb>:*)` and `Bash(dotnet run --project DeckFlow.CLI --no-build -- agent <verb>:*)` for each of `status`, `observe`, `discover`, `preview`, `apply`, `reject`, `rollback`, and `finish`. There is no session ask rule. The deny list contains both corresponding `init` prefixes, `Bash(*--authorization*)`, `Edit`, `Write`, `WebFetch`, and `WebSearch`. Deny matches take precedence over allow matches. [Claude Code permission rule evaluation](https://code.claude.com/docs/en/permissions)

From the repository, run `bash agent-skills/deckflow-agent/launch.sh <runId> --private-dir <dir>`. The launcher checks the GUID and resolves the physical directory path. It copies the template to a private temporary session directory and adds a `Read(//absolute/path/**)` deny rule and a `Bash(*/absolute/path*)` deny rule for the resolved private directory. A double slash anchors the Read rule at the filesystem root. It rejects directory paths containing pattern characters that would change the meaning of the rules. [Claude Code path patterns](https://code.claude.com/docs/en/permissions#how-path-patterns-match)

The launcher runs Claude from the repository root with `--settings <session-settings>`, `--permission-mode manual`, and `--append-system-prompt-file <session-prompt>`. The captured `claude --help` lists `manual` and mentions the prompt-file flag among the explicit flags. Appending the skill text and run ID loads them only for this session, with no global install. The user’s existing credentials, global settings, and hooks still load. The permission-mode flag overrides the global `defaultMode` for this session. Plain `claude` skips the generated settings, mode override, and skill prompt. `--dry-run` prints the final argv and generated settings without starting Claude. The temporary directory remains available for inspection or removal after the command exits. Launch with the same data-directory environment used for initialization. The launcher inherits it. [Claude Code settings locations](https://code.claude.com/docs/en/settings)

## Supervised operation required

The permission configuration alone cannot enforce this boundary. Skill frontmatter `allowed-tools` is not a restriction. Bash rules match command spelling and a prefix match does not validate the meaning of flags, arguments, or stdin. A wrapper such as `bash -c` itself matches none of the launcher’s allow prefixes and prompts in manual mode unless another loaded permission rule applies. The wildcard deny for `--authorization` is best-effort. A Read deny rule does not prevent Bash from reading a file. The user must keep manual permission mode and never use `bypassPermissions`, `acceptEdits`, `auto`, or `dontAsk`. Review every call outside the approved prefixes and decline any call that invokes a user-only action or accesses private input files. [Claude Code Bash permissions](https://code.claude.com/docs/en/permissions#what-a-bash-rule-matches)

Claude Code also runs its own built-in read-only commands (for example `echo`) without a prompt, even in manual mode, so "every call outside the approved prefixes prompts" does not hold for those. Live check on 2026-12-13 (headless, `--permission-prompts none`, launcher-generated settings): an allowed `agent status` ran and `echo` ran; `agent init`, `rollback --authorization`, `cat` of the private directory, an allowed verb chained with that `cat`, `touch`, `curl` and `bash -c` were all refused.

The CLI provides these enforced checks. The tests are in `DeckFlow.Core.Tests/Agent/AgentCommandTests.cs`.

| CLI behavior | Test |
| --- | --- |
| Initialization rejects missing user run and budget files. These checks require inputs and do not authenticate who invoked the command. | `Init_WithoutUserAuthorizationFile_Rejects` |
| Budget use persists across command invocations. | `Budget_CumulativeAcrossProcesses_NoReset` |
| Original-pool-only trim rejects discovery before reservation or provider calls. | `Command_DiscoverUnderPoolOnlyTrim_RejectsNoProviderCall` |
| Rollback receives a budget exemption only with valid authorization for the run and target. | `Command_RollbackWithoutUserAuthorization_ExemptionDenied` |
