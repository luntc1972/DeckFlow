# DeckFlow Studio — Local Setup and Operations

How to run DeckFlow.Studio locally and configure local knowledge base operations.

## Quick start — local Studio

From the repository root, run these commands in bash/WSL or PowerShell.

```bash
cd DeckFlow.Studio
dotnet run --launch-profile DeckFlow.Studio
```

Then open **http://localhost:5271** in a browser. The launch profile sets `ASPNETCORE_ENVIRONMENT=Development` and `launchBrowser` to `false`.

Studio boots against local SQLite and local artifact storage. Browsing and reviewing existing entries require no secrets. Studio does not sync with production.

Optional environment variables (set before `dotnet run`, or in a personal untracked wrapper script):

- `DECKFLOW_LLM_PROVIDER=claude` — subscription distiller, **$0** live spend (used by the P45 re-distill smoke)
- `DECKFLOW_DISABLE_AUTO_BROWSER=true` — no auto browser pop
- `DECKFLOW_LLM_CLI_COMMAND=[...]` — routes the claude CLI through WSL

### Headless test launch

From the repository root, run `bash scripts/run-studio.sh` for UI testing.
It serves Studio at http://localhost:5281 and never opens a browser.
Set `STUDIO_PORT` to change the port. The launcher refuses to start if the port is in use.
Data defaults to `%LOCALAPPDATA%\DeckFlow` when WSL can resolve the Windows folder, and to `${XDG_DATA_HOME:-$HOME/.local/share}/DeckFlow` otherwise. Set `STUDIO_DATA_DIR` to override the directory. The launcher builds the checkout CLI and sets `AgentWorkbench__CliPath` to its executable. Workbench is supported when Studio runs on Windows.

## Agent Workbench settings

In a supervised run the agent only proposes changes. The owner accepts or rejects each
proposal in the Workbench; the agent cannot apply one itself.

`AgentWorkbench:ApiKeyFile` is the optional path to the owner's API key file.
Studio passes the path unchanged to `agent init` only and never opens the file.
Without a local category database, `agent init` uses the key to get category data for card roles.
Run initialization also works without this setting.

Set it in Studio user secrets or use the `AgentWorkbench__ApiKeyFile` environment
variable. Keep it out of `appsettings.json` because the repository is public.
`scripts/run-studio.sh` forwards the environment variable unchanged. A Windows
CLI needs a Windows path, for example `C:\Private\credentials.txt`.

`AgentWorkbench:AgentPrivateDir` supplies the private folder path in the launch command.
Set it in Studio user secrets or use the `AgentWorkbench__AgentPrivateDir` environment
variable. Without it, the copied command contains a placeholder to replace before running it.

`AgentWorkbench:CheckoutPath` supplies the DeckFlow checkout path shown in the launch
instructions. Set it in Studio user secrets or use the `AgentWorkbench__CheckoutPath`
environment variable. Both settings accept absolute Windows drive paths or absolute WSL
paths. `scripts/run-studio.sh` forwards both environment variables unchanged. Restart Studio
after changing either setting.

## Requests that Studio refuses

Studio answers only at `localhost`, `127.0.0.1` and `[::1]`. Requests with a different Host receive HTTP 400:

> Request refused: host not allowed. Open Studio at http://localhost or http://127.0.0.1.

Studio can also start on other loopback addresses such as `127.0.0.2`, but it refuses every request sent to those addresses, so configure Studio to use `localhost`, `127.0.0.1` or `[::1]`.

Requests with a different Origin, or requests that require an Origin and omit it, receive HTTP 403:

> Request refused: origin not allowed. Open Studio directly and reload the page.

Open Studio directly. Access through a proxy or a hosts-file name is unsupported because Studio checks only the Host and Origin it receives.

## Where Studio keeps its local data

`Program.cs` → `ResolveStudioDataDirectory()`:

- If `MTG_DATA_DIR` is set → data lives under `%MTG_DATA_DIR%\studio\`
- If not set → data lives under `.\artifacts\studio\` (relative to the working dir)

Creator tools share Web’s local `category-knowledge.db` only when Web uses SQLite. With `DECKFLOW_DATABASE_PROVIDER=Postgres`, Web uses Postgres instead of this file. Set `MTG_DATA_DIR` to the same absolute data directory used by local Web (the directory containing that database, not its `studio` subdirectory). If unset, the category database resolves to `../artifacts` relative to the content root: run Web and Studio from their respective project directories for both to resolve the repository’s `artifacts` directory. The published Studio executable needs `MTG_DATA_DIR` set explicitly to share Web’s database.

Before changing `MTG_DATA_DIR`, stop Studio and move the existing data directory (including `content-kb.db` and its artifacts) from `<old MTG_DATA_DIR>/studio` to `<new MTG_DATA_DIR>/studio`. If the old setting was unset, use `<old working directory>/artifacts/studio` as the source. Otherwise Studio creates a new database and the existing pages appear empty.

Inside that folder:
- `content-kb.db` — SQLite store (sources, videos, site index, blocked videos, harvest runs, spend ledger)
- `content-kb\` — artifact root (distilled prompt files copied here)

Studio uses built-in feature flag defaults and keeps no flag database (`feedback.db` is no longer used).

For the P45 re-distill smoke you need **at least one enabled YouTube source and one
already-distilled video** in that DB. If empty, browse a channel + distill one video first
(that setup run is a WAIVED-setup-step, not a smoke pass/fail).

## Optional env vars for the smokes

| Var | Purpose | Default |
|-----|---------|---------|
| `MTG_DATA_DIR` | Share Web’s local category database and place Studio data under its `studio` subdirectory | unset → relative paths described above |
| `DECKFLOW_LLM_PROVIDER` | `claude` = subscription/$0; `openai` = metered (cap enforced) | unset (metered) |
| `DECKFLOW_LLM_MONTHLY_CAP_USD` | Monthly spend cap (P45 cap-block smoke) | `15.00` |
| `DECKFLOW_DISABLE_AUTO_BROWSER` | `true` stops the browser auto-pop | unset |

## Local creator tools and private artifact root

Studio hosts Creator Style (`/creator-style`), Creator Profile (`/creator-profile`), and YouTube Export (`/youtube-export`). Open Deck Builders (`/deck-builders`) to see linked accounts, total and included deck counts, and last crawl times. Select a builder to open their Creator Profile. The Harvest Creators page (`/creators`) allows local Suppress and Unsuppress actions; Harvest and Review honor them immediately without purging content.

Set `DECKFLOW_KB_ROOT` to an existing private directory outside the DeckFlow product checkout. Studio uses this before the optional `ContentKb:PrivateRoot` configuration setting. Publish exports to this private root for manual review and commit. The private root must be a different folder from Studio's data directory; Publish refuses to run when they are the same. Published means exported locally, not deployed. The public site no longer serves the corpus. Studio no longer synchronizes with production.

Open **Published** to browse exported Markdown files in the private root without accessing the database. Search titles, creators, and artifact text, narrow by tag, and select an artifact to preview its rendered Markdown. Refresh rescans the folders. Use the Published/Unpublished switch to browse either area; Unpublish (with inline confirmation) moves notes and their optional prompt sibling to `<kbRoot>/unpublished/<slug>/`, and Restore moves them back to `content-kb` without deleting files or overwriting an existing destination. Publish skips unpublished artifacts until you restore them on the Published page. Switch from Notes to Prompt to view and copy the paste-ready AI prompt.

Home and Review show four publish states: **Never published** (no export stamp), **Published-hidden** (previously exported but currently hidden), **Local-newer** (visible, with a local index newer than the export stamp), and **Published** (visible and up to date). Clear **Hide published** in Review to show **Published** and **Published-hidden** rows. Home no longer displays a production connection indicator. Publish records the export stamp for exported index entries only after the artifact copy succeeds. If recording fails after successful file writes, Studio warns “Exported, but the publish state could not be recorded.” The files remain exported. If a body copy fails part-way through, bodies copied before the failure are already updated, and no export stamp is recorded. Export never deletes files in the private root.

Unsuppress removes only the creator's own canonical-slug entry. If another creator's entry matches, the Harvest Creators page shows “Suppressed by another creator's entry.” Harvest includes current Harvest Creators display names in the representations passed to its suppression filter.

---

## Local knowledge base operations

Run CLI commands from the repository root. Every command below accepts `--db`; without it, the CLI uses `<cwd>/artifacts/content-kb.db`, not Studio's database. Set `--db` explicitly to your Studio database if operating on Studio data. The creator deck cache lives next to that database in `creator-deck-cache.db`.

Set `DECKFLOW_KB_ROOT` to an existing private directory outside the product checkout. The CLI resolves working artifacts to `MTG_DATA_DIR/content-kb` when set, otherwise `DECKFLOW_KB_ROOT/content-kb`; this is independent of `--db`. Studio instead works in its own data directory's `content-kb` subdirectory. When sharing a Studio database with CLI operations that read or write working artifacts, point `MTG_DATA_DIR` at the Studio data directory for those commands only.

### Harvest and distill

In Studio’s Harvest page, use **Skip** or **Block** on discovery or pending distillation rows. Manage excluded videos on the Skipped and Blocked pages. Failed and Filtered rows show their recorded reason below the video title when available. Select those rows and run Distill again to retry.

- `content-source-add` registers a source; `--url` and `--name` are required. `--type` defaults to `youtube_channel`; `podcast_rss` can also be registered, but harvest processes YouTube sources only.
- `harvest` fetches transcripts for enabled YouTube sources only. No required options; `--limit` defaults to five recent videos per source. `--enable-whisper` enables the optional audio fallback. For explicit `--video-ids`, supply `--source-id` when more than one YouTube source is enabled.
- `distill` processes harvested transcripts into artifacts. No required options; `--limit` defaults to five per enabled source, `--dry-run` estimates spend without processing, and `--video-ids` selects specific pending entries instead of applying the limit.

In Studio Harvest, select distilled, approved, or published videos and confirm both checkboxes on the Distill card. The CLI equivalent is `distill --video-ids <ids> --redistill`, which overwrites local notes and resets approval to pending.

To update legacy Commander bracket tags, run `retag-legacy-bracket-content --db <path-to-content-kb.db> --report preview.json` against the Studio database. Review the JSON, then run the command with the same `--db` and `--apply --expect-report preview.json` to re-distill the reviewed items.

Example invocations (replace the placeholder URL with the desired channel URL):

```bash
dotnet run --project DeckFlow.CLI -- content-source-add --url https://www.youtube.com/@ExampleChannel --name "Example Channel"
dotnet run --project DeckFlow.CLI -- harvest --limit 5
dotnet run --project DeckFlow.CLI -- distill --limit 5
```

### Creator Style seeding

First measure the creator's profile using Creator Profile. Use **Add account** to link any additional Archidekt or Moxfield usernames before measuring the combined collection. Review the deck sample. Decks with fewer than 90 cards across the mainboard and command zone are excluded by default. Use **Include** to override an automatic exclusion. If **Crawl + Measure** times out after saving card tags, Studio continues from the cache, up to four attempts total. The run stops if a timed-out attempt saves no tags. A later run can reuse saved tags. The Harvest Creators page links to Creator Profile by canonical slug, shows saved source or measurement status, and prefills the form from a saved source when available. Import the stated-rule seed, fuse it with the stored measured profile for the creator, then export the profiles and deck cache. Keep this order: fusion needs both the measured profile and imported rules, and export needs the resulting stored profile. Suppressed creators cannot be fused.

- `creator-style-import-stated` reads `DECKFLOW_KB_ROOT/creator-style-seed/creator-stated-rules.json` by default; `--file` overrides it. No required options.
- `fuse-profile` requires `--slug` (the creator slug).
- `creator-style-index-export` has no required options. Outputs default to `DECKFLOW_KB_ROOT/creator-style-seed/creator-style-profiles.json` and `creator-deck-cache.json` in the same directory; use `--profiles-output` and `--deck-cache-output` to override them.

These examples assume Studio was launched from its project directory with `MTG_DATA_DIR` unset. If set for Studio, use `<MTG_DATA_DIR>/studio/content-kb.db` instead.

```bash
dotnet run --project DeckFlow.CLI -- creator-style-import-stated --db ./DeckFlow.Studio/artifacts/studio/content-kb.db
dotnet run --project DeckFlow.CLI -- fuse-profile --db ./DeckFlow.Studio/artifacts/studio/content-kb.db --slug example-channel
dotnet run --project DeckFlow.CLI -- creator-style-index-export --db ./DeckFlow.Studio/artifacts/studio/content-kb.db
```

### LLM backend configuration

`DECKFLOW_LLM_PROVIDER` defaults to `openai` when unset or blank. OpenAI uses metered API requests authenticated by the process environment's `OPENAI_API_KEY`. `claude` uses the subscription CLI backend; authenticate the Claude CLI in the account and environment where it will run before distilling. Studio does not supply Claude credentials. On Linux/WSL and macOS the default command is `claude -p` with JSON output and `--allowedTools ""`. On Windows an override is required.

`DECKFLOW_LLM_CLI_COMMAND` is a JSON array of strings, not a shell command string. Element zero must be a nonblank executable name; null elements are invalid. Exactly one argument must equal `{instruction}` (case-sensitive, not embedded in another argument). An invalid placeholder produces `DECKFLOW_LLM_CLI_COMMAND must contain exactly one {instruction} placeholder in the argument list.` Malformed JSON produces `DECKFLOW_LLM_CLI_COMMAND must be a JSON array of string arguments with exactly one {instruction} placeholder.` Other validation errors are `DECKFLOW_LLM_CLI_COMMAND must contain at least one element for the executable name.`, `DECKFLOW_LLM_CLI_COMMAND must be a JSON array of strings; null elements are not supported.`, and `DECKFLOW_LLM_CLI_COMMAND element 0 must be the executable name.`

`DECKFLOW_LLM_CLI_TIMEOUT_SECONDS` defaults to 600 seconds (10 minutes) per attempt. The CLI can retry a timed-out invocation up to twice. The setting must parse as a positive number of seconds representable by `TimeSpan`, with no separate configured maximum. Invalid nonpositive or nonnumeric values produce `DECKFLOW_LLM_CLI_TIMEOUT_SECONDS must be a positive number of seconds.`

From a WSL shell, use the default native CLI (no override) or provide the equivalent explicitly:

```bash
export DECKFLOW_LLM_PROVIDER=claude
export DECKFLOW_LLM_CLI_COMMAND='["claude","-p","{instruction}","--output-format","json","--allowedTools",""]'
```

Windows Command Prompt examples, using a CLI authenticated inside WSL or on Windows respectively:

```bat
set DECKFLOW_LLM_PROVIDER=claude
set DECKFLOW_LLM_CLI_COMMAND=["wsl.exe","claude","-p","{instruction}","--output-format","json","--allowedTools",""]
```

```bat
set DECKFLOW_LLM_PROVIDER=claude
set DECKFLOW_LLM_CLI_COMMAND=["cmd.exe","/c","claude.cmd","-p","{instruction}","--output-format","json","--allowedTools",""]
```

## Run the standalone Windows executable

For Workbench setup, see [Agent Workbench in Studio (Windows)](../docs/agent-deckbuilding.md#agent-workbench-in-studio-windows).

Package DeckFlow.Studio as a self-contained `win-x64` executable you can run on a clean
Windows machine with **no .NET runtime or SDK installed**. This is the DIST-01 packaging
path.

### Prerequisites

- **Windows x64 machine** (no .NET install required — the runtime is bundled).
- **Build machine** with WSL and the .NET 10 SDK for Windows at
  `C:\Program Files\dotnet\dotnet.exe`.

### How to publish

From the repo root in WSL, run:

```bash
bash scripts/publish-studio.sh
```

From another directory, pass the full path to `publish-studio.sh`.

The script:

1. Invoke **`C:\Program Files\dotnet\dotnet.exe publish`** with
   `-p:PublishProfile=win-x64-selfcontained` (selects the
   `DeckFlow.Studio/Properties/PublishProfiles/win-x64-selfcontained.pubxml` profile).
2. Clean the output dir first (`artifacts/studio-release/`) so the script is re-runnable
   with no stale artifacts.
3. Strip non-distribution files (`*.pdb`, `*.xml`, `web.config`,
   `appsettings.Development.json`) from the output.
4. Zip the output folder to **`artifacts/DeckFlowStudio-<date>.zip`**.
5. Print the exe path + size in MB and the zip path + size.

The publish profile carries all the packaging properties (win-x64, self-contained,
single-file, native-lib self-extract, trimming off). Nothing in `DeckFlow.Studio.csproj`
is changed by this script, so the default `dotnet build` / `dotnet run` behavior is
unchanged.

### What the artifact contains — "single file" reality

The deliverable is **not** a literal single file. Blazor Server reads `wwwroot/` from disk
relative to the exe at startup (it cannot be embedded). The distribution folder contains:

```
artifacts/studio-release/
  DeckFlow.Studio.exe              (~116 MB, self-contained win-x64 bundle)
  DeckFlow.CLI.exe                 (self-contained win-x64 bundle)
  Data/                            (CLI data, including oracle-tags/latest.json)
  Knowledge/                       (CLI data)
  oracle-tags/                     (Studio's own copy)
  wwwroot/                         (~1.6 MB: _framework/blazor.server.js, CSS, etc.)
  appsettings.json                 (Logging config + Kestrel port pin)
  DeckFlow.Studio.staticwebassets.endpoints.json
```

The `wwwroot/` folder **must stay beside the exe**. If it is deleted or separated, the
Blazor UI freezes (404 on `/_framework/blazor.server.js`, no JS/CSS loaded).

The zip (`artifacts/DeckFlowStudio-<date>.zip`) contains the full folder ready to unzip
and run.

### How to launch

1. Unzip `DeckFlowStudio-<date>.zip` to any folder on the target Windows machine.
2. Double-click **`DeckFlow.Studio.exe`** (or run it from a command prompt / PowerShell).
   - The console window shows startup messages, including any errors (e.g. port already in
     use — free port 5271 or set a different loopback port as described below).
   - Set `MTG_DATA_DIR` to the absolute directory containing local Web’s `category-knowledge.db` before launching the published executable. If relocating existing Studio data, follow the migration note above.
3. Studio **opens your default browser automatically** at **http://localhost:5271** once it
   finishes starting. If it doesn't (or you closed the tab), browse there manually.
   To change the port, set `Kestrel__Endpoints__Http__Url=http://localhost:NNNN` as the startup
   log recommends. The packaged Kestrel endpoint takes precedence over `ASPNETCORE_URLS`. The browser
   opens the actual bound URL.
   Studio accepts only loopback bindings such as `localhost`, `127.0.0.1`, or `[::1]`.
   A wildcard, routable IP address, or non-localhost hostname prevents startup.
   To suppress the auto-open, set `DECKFLOW_DISABLE_AUTO_BROWSER=1` before launching.

On first launch Studio creates `content-kb.db` in the data dir. This is expected.

### Troubleshooting — the exe flashes open then closes immediately

A double-clicked exe closes its console window the moment it crashes, so a startup error can
vanish before you read it. Studio now **writes a log file to disk** so you can see what
happened after the fact:

- Look in **`<data dir>/logs/studio-<date>.log`** — by default `<working directory>/artifacts/studio/logs/`
  (or `<MTG_DATA_DIR>/studio/logs/` if you set that environment variable). The crash is
  recorded there as a `[FTL]` (fatal) entry with the full stack trace.
- **Most common cause: the port is already in use.** The log will show a Kestrel bind failure
  and a plain-language line: *"Startup bind failure — the configured port (default
  http://localhost:5271) is likely already in use…"*. Fix it by closing whatever already
  holds 5271 (another Studio instance, or the dev server), **or** launch on a different port:
  ```
  set Kestrel__Endpoints__Http__Url=http://localhost:5280
  DeckFlow.Studio.exe
  ```
  (then open the port you chose). Environment variables override `appsettings.json`.
- To keep the window open and watch errors live, launch from an already-open Command Prompt /
  PowerShell (`DeckFlow.Studio.exe`) rather than double-clicking — the console stays up.

### Basic flow needs no secrets

The basic browsing and review workflow works with **no secrets configured at all**. Studio boots against local SQLite and local artifact storage.

Distillation requires an appropriately configured LLM backend; no production credentials are needed.

LLM distill uses `DECKFLOW_LLM_PROVIDER=claude` (subscription, $0 spend) or
`OPENAI_API_KEY` (metered). Not required to just browse and review existing entries.

### Secrets via environment variables (clean machine — no SDK, no user-secrets)

On a machine where the .NET SDK is not installed, supply secrets as **environment
variables** (configuration key `:` separator → `__` in env vars):

| Config key | Environment variable | Required for |
|------------|----------------------|--------------|
| (env-only) | `MTG_DATA_DIR` | Shared local category database |
| `DECKFLOW_LLM_PROVIDER` | `DECKFLOW_LLM_PROVIDER` | LLM distill (default=openai) |
| (env-only) | `OPENAI_API_KEY` | OpenAI distill path |
| (override port) | `Kestrel__Endpoints__Http__Url` | Overrides the packaged Kestrel endpoint on port 5271 |

Example `_launch-studio.bat` wrapper that sets configuration then runs the exe:

```bat
@echo off
set MTG_DATA_DIR=C:\path\to\shared\artifacts
set DECKFLOW_LLM_PROVIDER=claude
set DECKFLOW_LLM_CLI_COMMAND=["cmd.exe","/c","claude.cmd","-p","{instruction}","--output-format","json","--allowedTools",""]
DeckFlow.Studio.exe
```

Studio loads user-secrets through `IConfiguration` when available with the .NET SDK. `DECKFLOW_LLM_PROVIDER` and `ContentKb:PrivateRoot` can be configured there. `OPENAI_API_KEY`, `MTG_DATA_DIR`, `DECKFLOW_KB_ROOT`, `DECKFLOW_LLM_CLI_COMMAND` and `DECKFLOW_LLM_CLI_TIMEOUT_SECONDS` are read from the process environment, not user-secrets.

### Optional ReadyToRun (faster cold start)

`PublishReadyToRun=true` is not enabled by default. It pre-compiles native code for
faster cold startup at the cost of ~15 MB extra executable size. For a single-operator
tool that starts once, the tradeoff is not worth it. To enable it for your own build,
add `-p:PublishReadyToRun=true` on the `dotnet publish` command line; do not commit that
flag to the profile so other operators keep the default-off behavior.
