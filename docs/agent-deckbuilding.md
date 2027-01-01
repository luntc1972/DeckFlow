# Deckbuilding agent

The DeckFlow `agent` command group works with an existing Commander deck. The user supplies the starting deck, goals, constraints, candidate pool, and budget. The agent gathers evidence and evaluates changes within that authorization. DeckFlow stores revisions and reports locally. The agent never publishes a deck.

| Mode | Use it to |
| --- | --- |
| `Tune` | Refine a deck through small changes, such as swapping a high-cost spell for ramp from an approved pool. |
| `Trim` | Cut an oversized list using removals from the original pool. Discovery is rejected before charging. |
| `Build` | Start with the sealed commanders and construct a legal 100-card deck using an approved pool. |
| `Analyze` | Diagnose and compare versions. Preview from the original or any stored analyze version, or compare against a version the user imported. Each preview or import creates a stored version without moving the current revision. Use `compare` for the report. Apply, rollback, and finish are unavailable in this mode. |

## Set up a run

Set `MTG_DATA_DIR` to an existing private data directory outside any Git worktree. On Windows, use a local fixed NTFS volume. On Linux, follow the storage rules below. The store keeps runs in its `agent-runs` subdirectory. Use the same data directory when you reopen the run. The `agent` group reads this environment variable. The options documented under [Agent CLI](../README.md#agent-cli) for the separate `tool` group do not configure an agent run.

On Windows, the CLI accepts WSL mount paths in arguments, including `--option=value`, and in `MTG_DATA_DIR`, `DECKFLOW_KB_ROOT`, `DECKFLOW_AGENT_INPUT_DIR`, and `DECKFLOW_AGENT_API_KEY_FILE`. It converts `/mnt/<drive>` or `/mnt/<drive>/...` to an uppercase drive letter and a path with backslashes. For example, `/mnt/c/decks/spec.json` becomes `C:\decks\spec.json`. The mount name must be exactly one ASCII letter. Other values are passed through as written. Examples include `/mnt/cc/x`, `/mntx/c`, `/home/user`, `mnt/c/x`, Windows paths, URLs, `-`, and empty values. WSL path conversion only runs on Windows. The CLI preserves every argument to `agent reject` so a rationale beginning with a mount path stays literal. The `agent preview --input` option requires a plain file name.

- For local knowledge, set the run spec's `knowledgeSource` to `Local` and put `category-knowledge.db` in the data directory.
- For production knowledge, set `knowledgeSource` to `ProductionCategories` and authorize that provider in the run spec. Put the key in `<private-dir>/agent-api.key` as UTF-8 text, set its permissions to `0600`, and run the launcher. On WSL, keep the private directory on a WSL-native filesystem (e.g. under `$HOME`) or a DrvFs mount with `metadata` enabled. The launcher sets `DECKFLOW_AGENT_API_KEY_FILE` and refuses an exported `DECKFLOW_AGENT_API_KEY`, even if empty. `DECKFLOW_AGENT_API_URL` defaults to `https://www.deckflow.gg` and accepts an absolute HTTP or HTTPS URL whose path is `/`, with no user info, query, or fragment. Keep the key out of command arguments and committed files.

Prepare a user-owned run spec and a separate budget JSON file. The run spec uses `schemaVersion: 1`. It identifies the `mode`, `commanders`, `initialDeck`, `canonicalCards`, and `knowledgeSource`. Seal any goals, constraints, card intents, tool settings, and provider permissions needed for the run. See the [run spec fields](../DeckFlow.Core/Agent/AgentCommandRunSpec.cs). Keep the spec, budget, and authorization files in the private directory.

Use the `id` of a Scryfall printing for each `cardId` and each `canonicalCards` key. Oracle IDs do not identify printings. Init creates the run and warns when Scryfall does not find a card, returns a different name, or cannot complete the lookup.

The budget JSON has four required fields. Set `observations`, `proposals`, and `acceptedRevisions` to the respective counts, and set `durationMinutes` to the run duration in minutes.

```json
{"observations": 10, "proposals": 10, "acceptedRevisions": 6, "durationMinutes": 20}
```

Use `initialStrategy` to describe how the deck plans to play. For example, a ramp deck might aim to cast its commander early and preserve a named payoff package. Set measurable goals for the changes you want, and use constraints or required packages to protect cards that the strategy depends on. Preview also accepts `strategicAssessments` for qualitative judgments about the baseline and candidate, with entries allowed only for goals of kind `StrategicAssessment`. These judgments cost no budget and never count as measured success. A complete Build preview requires a `Favorable` assessment for every strategic goal on the candidate deck. Finish checks those goals again on the applied deck.

- `OriginalOnly` is the default pool and the only pool for trim. It uses the initial deck as the pool.
- `ApprovedList` uses the user-supplied `approvedPool` and requires a nonempty list.
- `AllLegal` requires explicit user approval through `approveAllLegal`. Legality, constraints, and batch limits still apply.

For Build, set `mode` to `Build` and provide `commanders` and an `initialDeck` of fewer than 100 cards with those commanders in the command zone. The commanders alone are a valid starting deck. Set `poolMode` to `ApprovedList` and provide a nonempty `approvedPool` covering the initial main deck and the available additions, with their maximum quantities. The default batch allows 25 additions and zero removals.

Build runs cannot be worked through `launch.sh` because Build needs many applied batches in one session.

Each accepted draft batch increases the card count and must pass the hard deck constraints. Goals and required packages are checked on the completed deck. At 100 cards, including commanders, the deck must be legal, preserve the sealed constraints, contain the required packages, and meet its goals against their sealed targets. The final preview also requires a `Favorable` candidate assessment for every strategic goal before it can be applied. Finish requires every strategic goal on the applied deck to still be `Favorable`. `agent init` returns `UnsupportedGoal` for Build RoleCount, Castability, or Bracket goals with an `Increase` or `Decrease` direction and neither a floor nor a ceiling. Build does not compare measurements from different-sized drafts.

Build candidates are limited to approved cards from sealed candidate boards and EDHREC. In Build, discovery returns only cards in the approved pool. A truncated search can miss approved cards. Cards outside the approved pool can never be added. Finish succeeds only for the applied deck that passes final checks. If the run is blocked or exhausts its budget or deadline, finish reports the exact current draft, remaining slots, and any unresolved facts without finalizing it.

### Agent Workbench in Studio (Windows)

Supported setup: DeckFlow Studio on Windows, the agent's launch.sh session in WSL driving the Windows DeckFlow CLI, and a run root on a local NTFS drive outside any Git worktree.

Use the same `MTG_DATA_DIR` for Studio and the `launch.sh` session. For example, use `%LOCALAPPDATA%\DeckFlow` on a local NTFS drive outside every Git worktree. The store adds `agent-runs`, so runs land in `%LOCALAPPDATA%\DeckFlow\agent-runs\<run id>`. Leave `agent-runs` out of the configured value. Studio's launch command forwards `MTG_DATA_DIR` from WSL to Windows through `WSLENV`. See the [runtime boundary](../agent-skills/deckflow-agent/references/runtime-boundary.md).

Studio resolves the CLI as follows:

- Releases built by `scripts/publish-studio.ps1` or `scripts/publish-studio.sh` put `DeckFlow.CLI.exe` next to `DeckFlow.Studio.exe`, where Studio looks by default.
- To use another CLI, set `AgentWorkbench:CliPath` (environment variable `AgentWorkbench__CliPath`) to the absolute path of an existing file. `scripts/run-studio.sh` sets it to the checkout build.

The setup panel shows the run root, detected volume, supported setup, CLI path and its source, and any problems with setup instructions. Use **Re-check** to run the checks again without restarting Studio. Restart Studio after changing `MTG_DATA_DIR` or `AgentWorkbench__CliPath` so it picks up the new environment value.

The message “The agent CLI and Studio do not match” appears when the CLI reports an envelope schema version other than the one Studio expects, or when Studio gets no usable JSON envelope because the output is empty, is not JSON, or lacks a schema version. In the second case the received version is shown as `none`. Check that the CLI path in the message points to the intended file, and rebuild or republish Studio and the CLI from compatible builds.

Studio never reads the API key file or the private directory. It starts the CLI with only `MTG_DATA_DIR`, `SystemRoot`, `TEMP`, `TMP`, and `windir` in its environment and passes no proxy variables.

1. In Agent Workbench, choose **New run** and import your deck. Use **Continue** to set the mode and scope, goals and constraints, then budget, knowledge and permissions.
   - In step 2, choose **Approved list** to find a card to add or paste a list. The editor looks up cards on Scryfall and checks Commander legality and the commanders' colors.
   - If a pasted name cannot be added, the editor lists it with a reason.
   - In step 3, use **Find a card to protect** to filter the imported deck, then select the card to protect.
2. Choose **Initialize run** to create and open the run.
3. In **Launch the agent**, choose **Copy command**. Paste the command into a WSL terminal from your DeckFlow checkout and run it. If the command contains the private folder placeholder, replace it with your quoted WSL path before running it, or configure the setting and restart Studio. See [Agent Workbench settings](../DeckFlow.Studio/STUDIO-SETUP.md#agent-workbench-settings).
4. In Tune or Trim, wait for the agent to report its proposals in the terminal and end its turn. Review each preview in the Workbench. Choose **Accept** to apply a proposal or **Reject…** and enter a reason.
5. After deciding, tell the agent to continue in the terminal when you want another round. It reads the recorded decisions and uses the current revision for the next proposal.

The most recent decision appears as “Accepted at {time}: In: {cards in}. Out: {cards out}.” with the new revision label appended when available, or “Rejected at {time}: {reason}”.

The agent runs the CLI from the checkout with `dotnet run --project DeckFlow.CLI`. That version can differ from the CLI shipped with Studio. Windows drives used by the command must be mounted under `/mnt` in WSL.

Both the private folder and the run root must exist. Studio builds the command from path text without checking whether either folder exists. The launcher checks that the private folder exists and validates its resolved real path only when you run the command. The CLI checks that the run root exists.

The run page shows a deadline or budget banner when either limit ends the run. Before the
agent's first recorded action, **Launch the agent** shows the command and a line that
reports whether Studio is still waiting for that action.

In the deck panel, group cards by **Type** or **Role**. **My categories** is available when
the deck has owner categories. A card can appear in multiple role groups. When category
data was unavailable at initialization, role assignments come from card text only. Older
runs that predate stored card details show an ungrouped deck list.

The Workbench page does not show swap tests yet.

### Native Linux run storage

The Linux CLI checks the filesystem of the mount that contains `MTG_DATA_DIR`. It accepts ext4, xfs, and btrfs. The allow-list limits support to filesystem types covered by tests. It rejects network and FUSE filesystems and other local types, including overlay, tmpfs, ext2, ext3, f2fs, zfs, ntfs3, vfat, and exfat. This rules out the default Docker container layer and WSL Windows-drive mounts such as `/mnt/c`. Use a directory on the Linux filesystem under WSL.

The probe reads `/proc/self/mountinfo`. Any mount point strictly below the data directory gives an Unknown result, even if another mount hides it. This covers nested volumes and bind mounts on individual store files. The store returns `RunRootRejected` for Unknown and other unsupported results. The probe assumes that mount points in `/proc/self/mountinfo` use the same paths as the process. In a chroot or with a foreign `/proc`, those paths can differ.

On Linux the store creates directories with mode `0700` and files with mode `0600`, subject to a more restrictive umask. It refuses an existing `agent-runs`, run, or `blobs` directory if any group or other permission bit is set and leaves the directory mode unchanged. Existing files opened in place keep their modes. The store does not check ownership and relies on OS access checks. Crash durability on ext4 is unverified. macOS is unsupported.

### Publish the Linux CLI

From a Linux or WSL shell, run the script from the repository root. It needs a Linux .NET SDK with `node` on PATH, or under WSL a Windows .NET SDK (`dotnet.exe`) with `node.exe` on PATH. Both paths require `DeckFlow.Web/node_modules` for the TypeScript build.

```bash
bash scripts/publish-agent-cli-linux.sh
```

The script publishes a self-contained `linux-x64` build and prints the absolute path of the executable. The default output directory is `${XDG_DATA_HOME:-$HOME/.local/share}/deckflow/agent-cli/linux-x64/`. Pass an output directory as the sole argument to override it. Use a dedicated directory under a private Linux path. WSL checkout directories on Windows drives can have write bits that the script and launcher refuse.

The script refuses a non-empty output directory. To republish there, stop sessions using the old build, verify the exact output directory and its contents, then delete the old tree by hand. For example, if you verified `/home/alex/.local/share/deckflow/agent-cli/linux-x64` as your old publish directory, run the following and review the single confirmation prompt. Use your own verified absolute path as a quoted literal.

```bash
rm -rI -- '/home/alex/.local/share/deckflow/agent-cli/linux-x64'
```

Rerun the publish command after the directory is gone. For the guide's manual command examples, replace `dotnet run --project DeckFlow.CLI --` with the absolute path printed by the script.

### Check the Linux boundary

From the repository root, set `AGENT_CLI` to the absolute executable path printed by the publish script and run the check.

```bash
DECKFLOW_AGENT_CLI="$AGENT_CLI" bash agent-skills/deckflow-agent/tests/boundary-check.sh
```

This check needs a Linux .NET SDK on PATH with `node` and `python3` on PATH, `DeckFlow.Web/node_modules`, and restored projects (`dotnet restore DeckFlow.sln`). The account's real home must be on ext4, xfs, or btrfs. The real home and each ancestor must be owned by the launching user or root, have no group or other write bits, and contain no `.git` entry. Without passwordless sudo it prints `NOT RUN binary wrong-owner cases require passwordless sudo` for those cases.

### Draft a run spec

As the owner, run this command before `agent init`.

```bash
dotnet run --project DeckFlow.CLI -- tool draft-run-spec --deck "$DECK_URL" --output "$SPEC"
```

`--deck` accepts a deck URL, a decklist file, or `-` for a decklist on standard input. `--output` must name a new file in an existing directory. An existing file, an existing directory at that path, or a missing parent directory is rejected before loading the deck or sending requests. The command never overwrites a file. If the serialized draft exceeds the 256 KiB limit for `agent init`, the command fails without writing the output file.

To let a supervised agent save rulings for this deck, add `--deck-name <name>` to `tool draft-run-spec`. Use lowercase letters and digits joined by single hyphens, up to 64 characters. Set `DECKFLOW_RULINGS_DIR` in the launcher's environment to the full local path of an existing folder outside any Git checkout. In the session, `agent ruling <runId>` can list the named deck's rulings, save a ruling for a card in the current decklist, or send an every-deck suggestion for your review. An unnamed run can only send every-deck suggestions. Without the folder, the run continues without rulings. A ruling saved for the run's deck shows in the next Cut Lab observation. Saved deck rulings also apply to role-count goals in named runs. Catalog card roles, `discover` and `swap-test` do not use saved rulings. An agent save returns `OwnerRulingProtected` if it would replace a ruling you saved for that card in this deck or on the every-deck waiting list. To change that ruling, run `tool ruling-save` from your own terminal.

Add `--include-spec` to also return the full run spec as `data.spec` in the JSON reply on stdout.

Drafts supply the site seed defaults for every `analysis.*` flag in `toolSettings.featureFlags`, with three agent overrides. `analysis.multi-axis-score` is on so analysis observations include scores. `analysis.manabase.plan-presence` is off because it adds a role lookup that spends provider requests. Agent manabase runs use Casual mode, where the cEDH interaction lens is inactive. `analysis.manabase.cedh-interaction-lens` is off as a precaution. Edit the flag map in the draft JSON before running `agent init`. Init seals the supplied map as-is. Results can differ from runs drafted before these defaults were included.

The draft contains the commanders, initial deck, canonical card identities, and any surviving candidate boards. It explicitly sets `mode` to `Analyze`, `knowledgeSource` to `Local`, and `toolSettings.parameters["analyze.maxLineageDepth"]` to `"4"`. You can change the depth to an integer from 1 to 16. If you change the mode from `Analyze`, remove that parameter because init rejects it in other modes.

Review the draft and set your goals, constraints, tool settings (including `toolSettings.bracket`), pool mode, and any provider permissions. The draft grants no provider permissions. If you omit the pool mode, init seals `OriginalOnly` and `candidates` returns `UnsupportedPool`. With a pool that allows additions, the EDHREC source reports `NotAuthorized` unless you grant permission in the spec's `providers` list. Add `{"provider":"Edhrec","allowedData":["CommanderName"]}` to allow that lookup.

Unresolved commander or mainboard cards cause exit status 4 and no draft. Unresolved board cards, commanders on boards, and duplicate cards within a board are omitted with warnings. The command keeps board order and card order when applying the combined 250-card cap and reports how many cards it drops beyond that cap. Archidekt Sideboard cards are omitted with one warning giving their total count. When no board cards survive or the import supplies no boards, the draft omits `candidateBoards` and reports why. If Moxfield blocks the direct request, the importer sends the Moxfield deck URL to Commander Spellbook, which returns only commanders and mainboard cards.

A successful `tool draft-run-spec` includes `data.legalityWarnings`. Each warning has a `code`, up to 20 distinct `cards` in input order, and the full card-name `count`. All legality warnings apply only to commanders and the main deck. Candidate boards (maybeboard, sideboard, and considering) are excluded, including from `legality-unchecked`. Only `deck-size` also has a `total`, which counts commanders and main-deck cards. Codes are `commander-not-eligible`, `commander-pair-not-legal`, `banned-in-commander`, `not-legal-in-commander`, `outside-colour-identity`, `duplicate-cards`, `deck-size`, and `legality-unchecked`. These warnings leave the draft file, exit status, and free-text `warnings` unchanged.

### Commander ruleset

Set `toolSettings.bracket` using the December Commander tiers 1 Exhibition, 2 Battlecruiser, 3 Clash, 4 High-Power, and 5 Unlimited. An unset bracket means tier 3 for analysis, comparison, and bracket observations. Swap tests use bracket 4 when the run has no bracket. The Game Changer cap is a single number set by the owner and applies independently of the per-tier Game Changer limits. Tier 5 does not imply cEDH intent. Only the play experience determines that intent. EDHREC candidate pages still use the pre-December bracket names.

Initialization seals the current `toolSettings.commanderRulesetId` even when the run has no Game Changer cap. If the ID is missing or differs from the current ruleset, re-initialise the run. Until then, `analysis`, `compare`, `cutlab`, `manabase`, `bracket`, and `candidates` with a sealed bracket refuse to run, even when matching evidence is cached.

`GameChangerCapUnknown` at init can mean the Commander ruleset could not be read, even for a run without a cap.

### Seal candidate boards

Set `candidateBoards` to an ordered list of objects with `kind` and `cardIds`. The supported kinds are `Maybeboard`, `Sideboard`, and `Considering`. Use canonical IDs from `canonicalCards`. Archidekt drafts use Maybeboard. Moxfield drafts use Sideboard, then Considering. File and standard-input drafts use Sideboard, then Maybeboard. EDHREC follows all sealed boards in observation results. In Build mode, only candidates in the approved pool are returned.

Init returns `MalformedInput` (exit status 2) for an unknown or numeric board kind or a null `cardIds` list. Init returns `InvalidRunInput` for null board entries, repeated kinds, duplicate IDs within a board, IDs missing from the canonical catalog, commander IDs, and more than 250 card IDs across all boards. Init seals the supplied boards and their order. Board entries provide suggestions and do not change the candidate pool. Agent runs make no deck-site requests.

Initialize from the repository root as the user. Save the returned run ID and initial revision ID.

```bash
dotnet run --project DeckFlow.CLI -- agent init "$SPEC" "$BUDGET"
dotnet run --project DeckFlow.CLI -- agent status "$RUN_ID" --context
```

## Read the run context

`agent status <runId> --context` adds `data.context` to the normal status response. The names in `data.decklist` are unchanged and may include unverified names. `contextSchemaVersion` is 1, independent of the envelope version. The sealed part describes the objective, constraints, card intents, pool limits, candidate boards, permissions, batch limits, and allowlisted settings. Revision-specific fields identify the current revision and report its pool quantities. The [context contract](agent-run-context.md) lists every field and provides an example. Hard goals and constraints are limits. Soft goals are targets. Legal quantity exceptions are projected as sealed data. Current validation does not apply them.

`data.context.initialStrategy` is null for a blank note. Otherwise it contains `label: "untrusted"`, `text`, `truncated`, and `originalLength`. Text retains up to 2,000 UTF-16 code units without splitting a surrogate pair. `originalLength` counts the original UTF-16 code units. Card intent `intendedUse` uses the same wrapper and is null when blank. Package `id`, package `conditions` items, card intent `roles` items, and goal `subjectText` also use this wrapper, with null for blank values. Allowlisted `RoleCount` identifiers stay in `subject`. Other goals leave `subject` null. Match an untruncated `RequiredPackage` goal’s `subjectText` to its package’s `id`. Truncated excerpts can collide.

Context card references use `name` for lookup-verified names and `nameText` for unverified owner-supplied names, including names from older catalogs with unknown provenance. Treat `nameText` as bounded, labelled data. Both fields are null when the catalog has no name.

Selected fields from `data.context` show how a required package goal refers to its package.

```json
{
  "goals": [{"kind": "RequiredPackage", "subject": null, "subjectText": {"label": "untrusted", "text": "mana-base", "truncated": false, "originalLength": 9}}],
  "constraints": {"requiredPackages": [{"id": {"label": "untrusted", "text": "mana-base", "truncated": false, "originalLength": 9}, "conditions": [{"label": "untrusted", "text": "Keep blue mana available", "truncated": false, "originalLength": 24}]}]},
  "cardIntents": [{"roles": [{"label": "untrusted", "text": "mana source", "truncated": false, "originalLength": 11}]}]
}
```

`data.context.capabilities.analysisScoreEnabled` is true only when the sealed `analysis.multi-axis-score` flag is explicitly true. Provider availability and permission are determined separately.

Use the owner note to choose which evidence to inspect within the sealed goals. For example, in one supervised run the owner wants to cast the commander by turn four. Start with mana and castability diagnostics, using `manabase` and permitted `goldfish` evidence. In another run with the same deck, the owner wants to preserve a named combo package. Start with stored combo evidence or `spellbook` to check the package and its paths. If ambiguity would change the diagnosis, ask the supervising owner one focused question. The note cannot change goals, budget, or permissions.

Read full context at startup and after compaction. Use plain status for routine checks and reuse the sealed part. If the revision has changed, recompute quantities from that revision's decklist and sealed `maxQuantity`, or fetch fresh context before planning additions. Never combine revision-specific context and a decklist from different revisions. The context, decklist, and `data.decklistRevisionId` come from the same snapshot. The envelope `status` re-reads the run. If `status.currentRevisionId` differs from `data.context.revisionId`, refresh.

The pool reports `mode`, effective `removalsOnly`, `explicitUserApproval`, `additionsAllowed`, and `entries`. Additions require `removalsOnly: false` and `batchLimits.adds > 0`. Entries list main-deck limits only. An `AllLegal` pool has `entries: null` unless the run is removals-only, in which case entries list the original main deck. This rule is independent of the batch limit. Command-zone commitments appear in `commanders`. An ID sealed in both zones keeps its main-deck entry, and only main-deck copies count toward `currentQuantity`. For limited entries, `remainingAddQuantity` is zero when additions are unavailable and otherwise `max(0, maxQuantity - currentQuantity)`. Batch limits, prohibited cards, and copy limits still apply.

## Run commands

`agent init` stores card types, mana costs, roles, and owner categories.

Run these commands from the repository root. Set shell variables to the IDs returned by the CLI, and to local paths for the inputs. Use nonempty GUIDs in hyphenated form for run and revision IDs. Apply and reject use the preview ID returned by preview.

```bash
dotnet run --project DeckFlow.CLI -- agent observe "$RUN_ID" "$REVISION_ID" cutlab
dotnet run --project DeckFlow.CLI -- agent observe "$RUN_ID" "$REVISION_ID" bracket
dotnet run --project DeckFlow.CLI -- agent observe "$RUN_ID" "$REVISION_ID" goldfish
dotnet run --project DeckFlow.CLI -- agent observe "$RUN_ID" "$REVISION_ID" swap-test --input swaps.json
dotnet run --project DeckFlow.CLI -- agent observe "$RUN_ID" commander-categories --revision "$REVISION_ID"
dotnet run --project DeckFlow.CLI -- agent observe "$RUN_ID" "$REVISION_ID" candidates
dotnet run --project DeckFlow.CLI -- agent discover "$RUN_ID" "$REVISION_ID" --role ramp
dotnet run --project DeckFlow.CLI -- agent observe "$RUN_ID" "$REVISION_ID" diff --against "$OTHER_REVISION_ID"
dotnet run --project DeckFlow.CLI -- agent preview "$RUN_ID" < "$CHANGE_FILE"
dotnet run --project DeckFlow.CLI -- agent compare "$RUN_ID"
```

In Tune and Trim, make proposal decisions in the Workbench. For manual CLI decisions, rollback, or finish, open a terminal of your own outside the supervised session. Run from the repository root with the same `MTG_DATA_DIR` used to initialize the run. Set `RUN_ID` to your run ID. Run `dotnet run --project DeckFlow.CLI -- agent status "$RUN_ID"` and set `CURRENT_REVISION_ID` to `status.currentRevisionId`. Set `ANCESTOR_REVISION_ID` to a stored ancestor on the current revision’s lineage. For example, use `baseRevisionId` in `data.proposals` for the accepted proposal that created the current revision. Run the command for the action you want.

```bash
dotnet run --project DeckFlow.CLI -- agent apply "$RUN_ID" "$PREVIEW_ID"
dotnet run --project DeckFlow.CLI -- agent reject "$RUN_ID" "$PREVIEW_ID" "Preserve the current ramp package."
dotnet run --project DeckFlow.CLI -- agent rollback "$RUN_ID" "$CURRENT_REVISION_ID" "$ANCESTOR_REVISION_ID"
dotnet run --project DeckFlow.CLI -- agent finish "$RUN_ID"
```

Only the owner can import. Run this command from your own terminal when importing.

```bash
dotnet run --project DeckFlow.CLI -- agent import "$RUN_ID" --authorization "$AUTH_FILE" < "$DECK_FILE"
```

Observe the current revision in tune, trim, and build. Analyze can observe the initial revision or any indexed version. Use `--role` only for discovery and `--against` only for the `compare` and `diff` observation tools. The standalone analyze `agent compare` reads stored evidence. It is separate from the charged `agent observe … compare` tool. Each ranking group reports a `basis` of `ModelJudgment` when a model strategic judgment contributes to its order and `Measured` otherwise. See the [command reference](../agent-skills/deckflow-agent/references/commands.md) for more command options.

Use `cutlab` for an oversized pool with more than 100 cards and 101 to 150 non-commander cards. An out-of-range pool returns `ObservationUnsupported` without charging the Observation budget when its size is certain before the call, while a deck whose commander Cut Lab cannot confirm may still be charged and return `ObservationFailed`. For role evidence on a 100-card deck, use `discover --role`.

`analysis` requires `toolSettings.featureFlags["analysis.multi-axis-score"]` to be explicitly true in the sealed run spec. Set the flag in the run spec before `agent init`. A missing or false flag returns `ObservationUnsupported` without charging the Observation budget.

The `analysis` observation result has a nullable `coverage` object. Its `comboData` is `complete`, `incomplete`, `unavailable`, or `unknown`. Its `cardResolution` is `complete`, `incomplete`, or `unknown`. `resolvedCardCount` and `requiredCardCount` are nullable integers. `provisional` is a boolean, and `reasonCodes` is a string array with codes `combo-data-unavailable`, `combo-data-incomplete`, `combo-data-unknown`, `cards-unresolved`, `card-resolution-unknown`, and `score-unavailable`. Treat missing coverage on older evidence and conclusions that rely on provisional coverage as unknown. Never substitute a zero score.

Preview reads a JSON object on standard input with `baseRevisionId`, `adds`, and `removes`. Use the current revision as the base in tune and trim. Each add or removal identifies a `cardId`, positive `quantity`, and `zone`. Use an empty array when there are no entries on one side. For a trim run, preview a cut and review the validation, measured goals, and impact on the strategy before applying. For a tune run, compare alternative swaps and use a new preview after the base revision changes. Successful command execution can still yield an ineligible candidate. Read its evaluation before applying.

Rollback takes the expected current revision and an ancestor to restore. A user can supply `--authorization "$AUTH_FILE"` for authorized local rollback outside the supervised session. The file is JSON with `runId` and `targetRevisionId`, which must match the run and the ancestor revision. A supplied path with a missing, unreadable, malformed, or mismatched file returns `UserAuthorizationRequired` without charging budget or changing run state. A rollback without `--authorization` uses the ordinary budget and deadline checks. If all hard gates pass, an ordinary rollback to a complete Build ancestor with a Neutral or Unfavorable strategic assessment returns `RevisionRejected`. Finish selects from stored evaluations and returns the selected deck and applied revision history.

Only the user may import. Run import outside the supervised session. Supply a JSON deck on standard input with `schemaVersion: 1`, `commanders`, and `cards`. Each commander or card entry has an exact canonical `name` and a `quantity`. Include all sealed commanders. The authorization file contains `schemaVersion: 1`, the target `runId`, and `contentHash`, the lowercase SHA-256 of the exact bytes sent on standard input. The [import reference](../agent-skills/deckflow-agent/references/commands.md#import-standard-input-and-authorization) shows the format.

`candidates` returns ranked sources in sealed board order with EDHREC last. Build returns EDHREC candidates only when they are in the approved pool. It excludes commanders and cards in the selected revision, and uses the normal observation evidence reuse rules. With a sealed bracket from 1 through 5, EDHREC tries the bracket page first and tries the unfiltered commander page if the bracket page fails or has no cards. With no bracket, it requests only the unfiltered commander page. If the unfiltered page fails, EDHREC reports the source as `Unavailable`. Use the [observation reference](../agent-skills/deckflow-agent/references/commands.md#observation-tools) to read the returned ranks, New Cards flag, `decks` and `potentialDecks` counts, and source status. EDHREC candidates carry `canonicalCardId` when resolved from the run catalog or an authorized Scryfall exact-name lookup, and `canonicalCardId` is `null` otherwise. When it is not `null`, use the ID directly in preview `adds`. Preview still validates legality, color identity, and pool membership. Resolving IDs missing from the run catalog requires Scryfall `CardId` and `CardName` permissions.

### Test swaps

Run `agent observe <runId> <revisionId> swap-test --input <file>` to compare the observed deck with versions that make the listed swaps. Set `DECKFLOW_AGENT_INPUT_DIR`, put the JSON file directly in that directory, and pass only its plain file name. Use a regular file. The file and input directory cannot be links. Only `swap-test` accepts `--input` on `observe`.

```json
{
  "variants": [
    { "swaps": [{ "out": "Mind Stone", "in": "Sword of the Animist" }] }
  ]
}
```

Supply 1 to 20 variants with one or more swaps each. The run supplies the observed deck version, the keep list, the bracket, seed 1, and any saved card readings. The keep list covers locked cards and required package cards in that version. The test uses bracket 4 when the run has no bracket.

Swap tests require a Tune or Analyze run, bracket 3 to 5, and `CardName` permission for both Scryfall and Commander Spellbook. Tune runs with an original-only pool cannot test swaps. Missing, unreadable, or invalid input files and unsupported runs are refused before a charge.

The test also refuses invalid swaps before a charge. Each removal must name a card in the deck that is neither a commander nor on the keep list. A card cannot replace itself. When stored types identify nonbasic cards, a variant cannot remove or add the same one twice or add one already in the deck. In an approved-list Tune run, each incoming card must be in the approved pool. Variants with the same swap pairs and counts are duplicates in any order.

A test costs one observation and can make up to eight online requests. A failure during preparation or simulation still costs that observation. For example, an unresolved name, an incoming card with illegal or unknown Commander legality in Tune, or a request beyond the limit can cause the test to fail. An unchanged test returns its stored answer when one is available and still costs one observation.

The test first runs a short comparison of each variant against the observed deck. Up to five variants go on to confirmation runs. If there are more than five, the test ranks them by the change in their chance of winning by the chosen turn. It moves all but the two highest-ranked variants that lose interaction to the back of the line.

The other variants are reported as “Not confirmed.” “Not confirmed” does not mean the swap is bad. To get a confirmation run for a variant, test five or fewer variants or test it alone. “Can't tell” means the simulator cannot read a card or model a combo the answer depends on, and that is not a reason to cut the card.

## Privacy and provider access

The run seals the allowed providers and data types. Local knowledge reads category data from disk. Local knowledge can still be used alongside authorized network calls.

When the local category file cannot be used and `DECKFLOW_AGENT_API_KEY` or `DECKFLOW_AGENT_API_KEY_FILE` is set, the owner's `agent init` can send card names from the initial deck and its commanders to the DeckFlow production API. Candidate-board-only names are excluded. Supervised sessions never make this init lookup. Init can assign roles from card text when category data is unavailable.

The API client does not follow redirects. Set `DECKFLOW_AGENT_API_URL` to the final HTTPS address. Plain HTTP is allowed only for a loopback address.

When a preview adds a card later, the preview assigns its roles using that card alone, without the rest of the deck or the commander. Those roles can differ from the roles the same card would get at init.

| Provider | What can leave the machine |
| --- | --- |
| Scryfall | Authorized discovery sends card queries. Card resolution and fact lookups can send card IDs or names. Swap tests can look up cards by name. The Workbench add-card controls can send typed or pasted names. |
| Commander Spellbook | Authorized combo observations and the `cutlab`, `manabase`, `bracket`, `analysis`, `compare`, and `swap-test` deck tools can send card names. These observations also require Scryfall card-name permission. |
| DeckFlow production API | Production knowledge calls can send commander names or card names, depending on the tool, along with the API credential. |
| EDHREC | Only `candidates` can send a commander name (in the page URL), and only when the run spec authorizes `Edhrec` for `CommanderName`. A bracketed request also includes the bracket slug. Sealed deck tools suppress EDHREC. |
| EDHTop16, Scryfall Tagger | Sealed deck tools suppress these lookups locally and can report the resulting evidence gaps. |

Outside a run, `tool draft-run-spec` loads a deck URL from its deck site and sends card names or printing hints (set code and collector number) to Scryfall's collection endpoint to resolve the deck and boards. If Moxfield blocks the direct request, the command sends the Moxfield deck URL to Commander Spellbook. When the collection lookup misses, card names may also be sent to Scryfall's throttled card search. Fallback searches stop at the first failure. Collection requests retry transient failures through the shared Scryfall pipeline.

Run authorization files and budget files are user inputs. Observe only the deck and tools needed for the run. Observations consume budget even on cache hits and can stay charged after a provider failure.

## Budget, status, and recovery

The user supplies the budget at init. For example, a budget file can contain the following limits.

```json
{
  "observations": 8,
  "proposals": 4,
  "acceptedRevisions": 2,
  "durationMinutes": 30
}
```

The run seals the limits and deadline. `status` reports usage, remaining capacity, exhausted counters, the current revision, and observation health.

| Counter | How it is used |
| --- | --- |
| `Observations` | An observation costs one. Automatic goal measurement spends one total for the baseline and candidate when capacity and a producer are available. Bracket measurement has its own nested-request allowance, separate from the allowance shared by RoleCount and Castability. When measurement cannot run, affected goals can remain Unknown. |
| `Proposals` | Each new preview or authorized import costs one. An identical stored preview can be replayed without another proposal. |
| `AcceptedRevisions` | Apply needs capacity on this counter. Rollback does not refund it. |
| `Duration` | Elapsed run time against the limit set by `durationMinutes`. |

Check each counter. Preview and import can still run when Observations are exhausted if their other requirements hold. Apply can use an eligible stored preview with AcceptedRevisions capacity. The observation gate blocks new calls when any of the three count limits is exhausted.

After an interruption, use `status` with the same run ID and data directory. Reopening discards incomplete temporary writes and checks the committed state. Earlier reservations stay charged. Read the current revision and counters before retrying a command. A corrupt committed state is reported as `StateCorrupt`.

After deadline expiry, a supervised Tune or Trim agent reports the reason and stops. In Analyze, the agent can still read stored results with `status` and `compare`. You can run `status` and `finish` after deadline or budget exhaustion, and use a separately authorized local rollback after expiry. Tune and Trim finish work from stored evidence and can still return a stored or eligible result.

## Evidence and comparison

Preview and user-authorized import attempt to measure sealed goals. DeckCount and RequiredPackage use built-in evaluation. In Tune, a proposal that adds the missing cards of a required package counts as progress by itself. The new deck must hold the package's exact cards and pass package verification, including any required Spellbook evidence. If the package has a RequiredPackage goal, that goal's sealed priority is weighed against regressions within tolerance. If it has none, any regression in another goal blocks the proposal unless another goal improves at a higher priority. A proposal that leaves any required package incomplete is refused, so complete all of them in the same proposal. RoleCount uses local category knowledge and Cut Lab's scorable roles, with the bundled Oracle-tag role index when the sealed flag enables it. In a run with a deck name, the count applies the deck's saved rulings. After a rulings change, repeating a preview measures again for one Observation only if its base is the run's current revision. In an analyze run, save rulings before creating versions because a refinement based on another stored version keeps its old count until its base is measured again, then shows `Unknown` due to incompatible source fingerprints and is not comparable even if you repeat its preview. `agent init` rejects RoleCount goals with `UnsupportedGoal` unless the knowledge source is `local`. Castability uses card facts and `CastabilitySimulator` to estimate mean on-curve cast percentage for scorable spells. Deck validation uses card facts to check Commander legality, including the Commander ban ruleset. Bracket goals are soft only and use the Count unit. They measure the deck’s Commander bracket floor tier (1–5). A provisional floor, unavailable combo data, or a missing or mismatched sealed Commander ruleset yields Unknown. Bracket measurement requires sealed `CardName` permission for both `Spellbook` and `Scryfall`. If either permission is missing, Bracket goals stay Unknown with an omission reason.

- A production knowledge 404 means the API or key is unavailable for that request. Leave affected evidence Unknown.
- A complete empty HTTP 200 response is known empty. For a truncated response, the visible results are partial and required-goal evidence stays Unknown unless a Spellbook proof supplies a package verdict.
- Cache hits are charged and provide no additional independent evidence. When a later measurement is omitted, the store reuses earlier available evidence only for an identical `DeckHash`. The analyze compare notice identifies the version, goal, original measurement time, and later omission reason.
- Analyze compare reports the stored deck lists, lineage, validation failures, evidence gaps, and trade-offs. Report only the ordering the CLI supports. Unknown required goals can prevent ordering.

Preview checks required packages that need Spellbook evidence before you decide
whether to apply. Use the [package verification reference](../agent-skills/deckflow-agent/references/commands.md#preview-package-verification)
to interpret the result and plan your Observation budget.

Finish, rollback, and the finish report use stored package evidence and never contact Spellbook. If observations conflict and no valid preview pin settles the conflict, the package counts as unverified. For a deck that was never previewed, run `observe spellbook` while it is the current revision to verify the package.

CLI `compare` is available in Analyze and
does not run a package check. When a required package needs Spellbook evidence,
Core's two-preview comparison returns `RevisionNotComparable` if either
preview lacks compatible package evidence.

When a sealed required package asks for Spellbook evidence, an available
`observe spellbook` result includes `data.comboInventory.proof`. The proof
reports `coverage` as `Exact` or `Unsupported` with a `coverageReason`, and
`scan` as `Complete` or `Incomplete` with `scanReasons`. `MoreResults` means the
provider indicated another unread page and leaves a package `Unknown` when
no valid witness was found.
`PaginationUnknown` means the provider response carried no paging information and the scan is incomplete.
Each such package
has one entry in `packageResults` with its `packageId` and `status`. Evidence
completeness is `Unknown` if the included bucket is missing. With that bucket
present, a missing almost-included bucket, a malformed almost-included row,
truncation, an incomplete scan, or unsupported coverage makes the evidence
`Partial`. Otherwise, the evidence is `Complete`.

Only `Witnessed` satisfies the Spellbook requirement for a package. A matching
included row can establish `Witnessed` even if the scan is `Incomplete`. A
malformed row or a row with an ambiguous card identity cannot establish a witness.
`NotListed` means an `Exact`, `Complete` scan found no combo fully contained in
the submitted deck that matched the package.
`Unknown` means there was no witness and the scan was `Incomplete` or coverage
was `Unsupported`. Run `observe spellbook` once more if the run can still observe. An
`Incomplete` scan or `Unsupported` coverage is not cached, so the retry reaches
Spellbook. Packages with any card quantity above 1 or with required conditions
are `Unsupported`, with a `reason` of `QuantityAboveOne` or
`RequiredConditionsPresent`. These packages can never be verified. The
`CardsNotInDeck` reason means the package cannot be verified against the
current deck. It can be checked once all its cards are in the required zones
and quantities. If ambiguous card identity prevents confirming deck membership
for an otherwise eligible package, the incomplete scan reports `Unknown`.
If a package card is absent from the deck and the scan reports an ambiguous card identity, the result is `Unknown` and repeating the observation will not change it until the card is added.

The proof checks every included row. The output shows up to 20 included rows
and up to 15 almost-included rows. The proof establishes only that Spellbook
lists the combo for these cards. It does not establish that the combo works in
this deck or is reachable. Output omits `settings.parameters`, `settings.seed`,
and the package results' `witnesses`. Stored evidence retains them. Runs keep
evidence stored before proofs were added. One new successful `observe spellbook`
refreshes it for the selected revision.

Use `goldfish` on the current revision in Tune and Trim, or on an eligible stored version in Analyze. The run owner must seal these settings:

- In `toolSettings.parameters`, set `goldfish.package` to the exact ID of a required package, `goldfish.trials` to an integer string from 2 through 20,000, and `goldfish.maxTurn` to an integer string from 1 through 20.
- Set `toolSettings.seed` to an integer from 0 through 2,147,483,647.

Use goldfish numbers only as context. Never use them to name a winner, claim a version is better, or give a significance verdict.

## Supervised Claude Code session

After init, launch from the repository root with the same data-directory environment.

```bash
bash agent-skills/deckflow-agent/launch.sh "$RUN_ID" --private-dir "$PRIVATE_DIR"
```

For a native Linux session, export the same Linux `MTG_DATA_DIR` used for init and set `AGENT_CLI` to the absolute executable path printed at publish time. Add `--agent-cli` to opt in. Omitting it keeps the default project invocation.

```bash
bash agent-skills/deckflow-agent/launch.sh "$RUN_ID" --private-dir "$PRIVATE_DIR" --agent-cli "$AGENT_CLI"
```

Use the canonical absolute path to a regular file executable by the launching user. Components may contain only ASCII letters, digits, dots, underscores, and hyphens. Empty components, `.`, `..`, and symlink aliases are refused. The executable must be outside the private, session input, and effective Claude config directories, and outside any `.git` directory.

The executable's parent directory is the publish tree. The launching user must own the entire tree, which must contain no symlinks. The launching user or root must own each ancestor. No entry in the tree or ancestor directory may have group or other write bits. This excludes sticky world-writable ancestors such as `/tmp`. See the [session permissions](../agent-skills/deckflow-agent/references/runtime-boundary.md#session-configuration) for the allowed command forms.

The launcher sets manual permission mode and loads the skill and run ID for that session. The generated rules allow the documented agent command prefixes only for that run ID. The launcher exports `DECKFLOW_AGENT_RUN_ID`, which the CLI checks before opening a run or charging budget. The generated rules deny init, import, apply, reject, rollback, finish, authorization arguments, edits, web search, web fetch, and direct access through the generated private-directory patterns. The launcher grants Write permission in the session input directory shown in the system prompt (`$DECKFLOW_AGENT_INPUT_DIR`). In a supervised session, save preview change JSON there with the Write tool and use the session command prefix with `agent preview <runId> --input <file-name>` using a plain file name. The stdin example above remains available for manual use. Runs without a key file can use private directories under `/mnt/<drive>/`. On `/mnt/<drive>/`, those patterns cover the resolved as-typed spelling, its fully lowercase form, and the on-disk spelling when each directory component can be matched. Other mixed-case spellings can still evade these rules. The launcher also exports `DECKFLOW_AGENT_SUPERVISED=1`. With that flag set, the CLI refuses `apply`, `reject`, `rollback`, and `finish` with `UserAuthorizationRequired` before opening the run. It also refuses authorized imports with `ImportNotAuthorized` before reading authorization files or import input. The user holds the private files and reviews commands outside the allowed prefixes. Keep approvals confined to permitted actions for the supplied run ID. Two sessions can use the same run. Use one session per run so you can review and decide on one round at a time.

These rules provide supervised permission controls. They do not provide an OS-level sandbox. Operating-system access remains governed by the process permissions. Use `--dry-run` to inspect the generated settings without starting Claude. See the [runtime boundary](../agent-skills/deckflow-agent/references/runtime-boundary.md) for inherited settings, path restrictions, and WSL setup.
