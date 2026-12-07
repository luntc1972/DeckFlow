# DeckFlow Studio — Local Setup & Secrets

How to run DeckFlow.Studio locally and (only if you need it) configure user-secrets.

## Quick start — local Studio

Studio boots against local SQLite and local artifact storage. Browsing and reviewing existing entries require no secrets. Studio does not sync with production.

From the repository root (the directory containing `DeckFlow.Studio/`), just run the batch file you already have:

```
DeckFlow.Studio\_run-claude.bat
```

Then open **http://localhost:5271** in a browser.

That script sets:
- `DECKFLOW_LLM_PROVIDER=claude` — subscription distiller, **$0** live spend (used by the P45 re-distill smoke)
- `DECKFLOW_DISABLE_AUTO_BROWSER=true` — no auto browser pop
- `ASPNETCORE_ENVIRONMENT=Development`
- `DECKFLOW_LLM_CLI_COMMAND=[...]` — routes the claude CLI through WSL

## Where Studio keeps its local data

`Program.cs` → `ResolveStudioDataDirectory()`:

- If `MTG_DATA_DIR` is set → data lives under `%MTG_DATA_DIR%\studio\`
- If not set → data lives under `.\artifacts\studio\` (relative to the working dir)

Creator tools share Web’s local `category-knowledge.db`. Set `MTG_DATA_DIR` to the same absolute data directory used by local Web (the directory containing that database, not its `studio` subdirectory). If unset, the category database resolves to `../artifacts` relative to the content root: run Web and Studio from their respective project directories for both to resolve the repository’s `artifacts` directory. The published Studio executable needs `MTG_DATA_DIR` set explicitly to share Web’s database.

Inside that folder:
- `content-kb.db` — SQLite store (sources, videos, site index, blocked videos, harvest runs, spend ledger)
- `content-kb\` — artifact root (distilled prompt files copied here)
- `feedback.db` — Studio’s own feature-flag and feedback store, separate from Web.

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

Studio hosts Creator Style (`/creator-style`), Creator Profile (`/creator-profile`), and YouTube Export (`/youtube-export`). The Creator Sources page allows local Suppress and Unsuppress actions; Harvest and Review honor them immediately without purging content.

Set `DECKFLOW_KB_ROOT` to the private directory containing `content-kb/`. Studio uses this before the optional `ContentKb:PrivateRoot` configuration setting. Publish exports to this private root for manual review and commit. The public site no longer serves the corpus. Studio no longer synchronizes with production.

---

## Run the standalone Windows executable

Package DeckFlow.Studio as a self-contained `win-x64` executable you can run on a clean
Windows machine with **no .NET runtime or SDK installed**. This is the DIST-01 packaging
path.

### Prerequisites

- **Windows x64 machine** (no .NET install required — the runtime is bundled).
- **Build machine** (where you run the publish step): .NET 10 SDK for Windows at
  `C:\Program Files\dotnet\dotnet.exe` — this is the machine where you checked out the
  repo and where `scripts/publish-studio.ps1` runs.

### How to publish

**From Windows PowerShell (primary):**

```powershell
# From the repo root
.\scripts\publish-studio.ps1
```

**From WSL bash:**

```bash
# From the repo root (or anywhere — the script cds to the repo root)
bash scripts/publish-studio.sh
```

Both scripts:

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
is changed by these scripts, so the default `dotnet build` / `dotnet run` behavior is
unchanged.

### What the artifact contains — "single file" reality

The deliverable is **not** a literal single file. Blazor Server reads `wwwroot/` from disk
relative to the exe at startup (it cannot be embedded). The distribution folder contains:

```
artifacts/studio-release/
  DeckFlow.Studio.exe              (~116 MB, self-contained win-x64 bundle)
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
     use — kill whatever is on 5271 or override the port via `ASPNETCORE_URLS`).
   - Set `MTG_DATA_DIR` to the absolute directory containing local Web’s `category-knowledge.db` before launching the published executable.
3. Studio **opens your default browser automatically** at **http://localhost:5271** once it
   finishes starting. If it doesn't (or you closed the tab), browse there manually.
   (`appsettings.json` pins Kestrel to this port; you can override it at runtime with
   `ASPNETCORE_URLS=http://localhost:XXXX` — the auto-open follows the actual bound URL.)
   To suppress the auto-open, set `DECKFLOW_DISABLE_AUTO_BROWSER=1` before launching.

On first launch Studio creates `content-kb.db` in the data dir. This is expected.

### Troubleshooting — the exe flashes open then closes immediately

A double-clicked exe closes its console window the moment it crashes, so a startup error can
vanish before you read it. Studio now **writes a log file to disk** so you can see what
happened after the fact:

- Look in **`<data dir>/logs/studio-<date>.log`** — by default `artifacts/studio/logs/`
  beside the exe (or under `MTG_DATA_DIR/studio/logs/` if you set that env var). The crash is
  recorded there as a `[FTL]` (fatal) entry with the full stack trace.
- **Most common cause: the port is already in use.** The log will show a Kestrel bind failure
  and a plain-language line: *"Startup bind failure — the configured port (default
  http://localhost:5271) is likely already in use…"*. Fix it by closing whatever already
  holds 5271 (another Studio instance, or the dev server), **or** launch on a different port:
  ```
  set ASPNETCORE_URLS=http://localhost:5280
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
| `MTG_DATA_DIR` | `MTG_DATA_DIR` | Shared local category database |
| `DECKFLOW_LLM_PROVIDER` | `DECKFLOW_LLM_PROVIDER` | LLM distill (default=openai) |
| `OPENAI_API_KEY` | `OPENAI_API_KEY` | OpenAI distill path |
| (override port) | `ASPNETCORE_URLS` | Only if overriding the pinned 5271 port |

Example `_launch-studio.bat` wrapper that sets secrets then runs the exe:

```bat
@echo off
REM ⚠ WARNING: This file holds secrets. DO NOT commit it. DO NOT share it.
REM            It is listed in .gitignore; keep it in the exe folder only.
set MTG_DATA_DIR=C:\path\to\shared\artifacts
set DECKFLOW_LLM_PROVIDER=claude
DeckFlow.Studio.exe
```

**The `.bat` file holds secrets and is NOT committed or distributed** (public repo). Keep
it in the same folder as the exe on the target machine only, and exclude it from any
file sharing that would expose it.

If the .NET SDK is installed, user-secrets can also be used for local LLM credentials.

### Optional ReadyToRun (faster cold start)

`PublishReadyToRun=true` is not enabled by default. It pre-compiles native code for
faster cold startup at the cost of ~15 MB extra executable size. For a single-operator
tool that starts once, the tradeoff is not worth it. To enable it for your own build,
add `-p:PublishReadyToRun=true` on the `dotnet publish` command line; do not commit that
flag to the profile so other operators keep the default-off behavior.
