# DeckFlow runtime boundary

## User and model actions

The user launches the supervised session, runs `agent init` beforehand, writes and holds the run spec, budget, and rollback authorization files outside the repository, and is the only party who can invoke rollback with `--authorization`. The model may use `status`, `observe`, `discover` where permitted, `preview`, `apply`, `reject`, rollback without authorization, and `finish`. The user reviews every Bash call and approves only the documented model actions for the supplied run ID. Inspect all arguments and the typed stdin on preview calls.

## Session configuration

The checked-in [claude-settings.json](../claude-settings.json) is the permission template. It sets `permissions.defaultMode` to `default`. The allow list consists of `Bash(dotnet run --project DeckFlow.CLI -- agent <verb>:*)` and `Bash(dotnet run --project DeckFlow.CLI --no-build -- agent <verb>:*)` for each of `status`, `observe`, `discover`, `preview`, `apply`, `reject`, `rollback`, and `finish`, with no other allow entries. The deny list contains both corresponding `init` prefixes, `Bash(*--authorization*)`, `Edit`, `Write`, `WebFetch`, and `WebSearch`. The `ask` list contains `Bash`. An ask match takes precedence over allow, so those prefixes still require review. [Claude Code permission rule evaluation](https://code.claude.com/docs/en/permissions)

From the repository, run `bash agent-skills/deckflow-agent/launch.sh <runId> --private-dir <dir>`. The launcher checks the GUID and resolves the physical directory path. It copies the template to a private temporary session directory and adds a `Read(//absolute/path/**)` deny rule and a `Bash(*/absolute/path*)` deny rule for the resolved private directory. A double slash anchors the Read rule at the filesystem root. It rejects directory paths containing pattern characters that would change the meaning of the rules. [Claude Code path patterns](https://code.claude.com/docs/en/permissions#how-path-patterns-match)

The launcher runs Claude from the repository root with `--settings <session-settings>`, `--permission-mode default`, and `--append-system-prompt-file <session-prompt>`. The captured `claude --help` mentions the prompt-file flag among the explicit flags. Appending the skill text and run ID only for this session avoids requiring a plugin manifest or a global skill install. The launcher's `CLAUDE_CONFIG_DIR` also places Claude's session configuration in the temporary directory. Claude needs credentials available there or through the environment. `--dry-run` prints the final argv and generated settings without starting Claude. The temporary directory remains available for inspection or removal after the command exits. Launch with the same data-directory environment used for initialization. The launcher inherits it. [Claude Code settings locations](https://code.claude.com/docs/en/settings)

The captured help lists `manual` among the permission mode choices and omits `default`. The launcher requests the required `default` value. Check that the installed Claude binary accepts it before operating the skill.

## Supervised operation required

The permission configuration alone cannot enforce this boundary. Skill frontmatter `allowed-tools` is not a restriction. Bash prefix rules match command spelling. Claude Code can evaluate parts of supported compound commands, but a wrapper or a different spelling in a compound command can evade a prefix rule. A Read deny rule does not prevent Bash from reading a file. The user must keep default permission mode, avoid bypassPermissions, acceptEdits, and automatic approvals, and review each Bash call before approval. Approve the current call only. Decline commands with wrappers, extra shell operations, private-file operands, or user-only options. For a preview, review its typed JSON input as well. [Claude Code Bash permissions](https://code.claude.com/docs/en/permissions#what-a-bash-rule-matches)

The CLI provides these enforced checks. The tests are in `DeckFlow.Core.Tests/Agent/AgentCommandTests.cs`.

| CLI behavior | Test |
| --- | --- |
| Initialization rejects missing user run and budget files. These checks require inputs and do not authenticate who invoked the command. | `Init_WithoutUserAuthorizationFile_Rejects` |
| Budget use persists across command invocations. | `Budget_CumulativeAcrossProcesses_NoReset` |
| Original-pool-only trim rejects discovery before reservation or provider calls. | `Command_DiscoverUnderPoolOnlyTrim_RejectsNoProviderCall` |
| Rollback receives a budget exemption only with valid authorization for the run and target. | `Command_RollbackWithoutUserAuthorization_ExemptionDenied` |
