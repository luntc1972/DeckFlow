# Retag legacy Commander bracket content

Use this command against an initialized Content KB to re-distill content tagged with the legacy Commander bracket rules. The preview selects items with a stored bracket tag of `Core`, `Upgraded`, or `Optimized`, or with `cEDH` without `Unlimited`. Tag matching is case-insensitive. Selection includes items in any distill status and items from disabled sources.

Reports identify items by typed natural keys. A `youtube_channel` key contains the YouTube video ID. A `podcast_rss` key contains the RSS GUID. Reports never use database row IDs.

## Preview, review, and apply

1. Run the preview to write a JSON report with the selected items, counts by tag, and projected spend at full distillation cost per item. An item without a stored transcript has a zero projection. Preview makes no LLM calls and leaves stored content and artifacts unchanged. Preview runs without changing the schema and exits 2 if the required Content KB tables are missing.
2. Review the selected keys and projected spend. Pass the reviewed preview file to `--expect-report` with `--apply`. Apply processes only the keys listed in that file, in report order. Apply refuses a preview that repeats the same typed key. Apply writes an initial report with `InProgress` set to `true` before processing any item, so the report parent directory must exist and the destination must be writable. Every final report sets `InProgress` to `false`. Stop if the preview is empty. Apply refuses an empty preview with exit code 2.
3. Read the apply report before exporting or publishing.

`--report` must use a path distinct from the SQLite database and the reviewed preview. The command refuses an existing report target with a SQLite database header or, on apply, bytes identical to the reviewed preview. The content check applies through symbolic links and hard links.

Apply requires `DECKFLOW_LLM_PROVIDER=claude` and a working Claude CLI subscription. The provider value is case-insensitive and surrounding whitespace is ignored. An unset or blank value selects metered OpenAI, and apply refuses it with exit code 2, as it does an explicit `openai` value.

Set `MTG_DATA_DIR` or `DECKFLOW_KB_ROOT` so apply can write artifacts to the same `content-kb` directory as the distill command. `MTG_DATA_DIR` takes precedence. If both settings are unset or blank, each reviewed item fails with the same artifact-root error, apply exits 1, and the database stays unchanged. With an artifact root configured, unsupported provider values such as `codex` likewise fail every reviewed item with the same provider error and exit 1, leaving the database unchanged.

For SQLite, `--db` defaults to `artifacts/content-kb.db`.

```sh
dotnet run --project DeckFlow.CLI -- retag-legacy-bracket-content --db artifacts/content-kb.db --report retag-preview.json
DECKFLOW_LLM_PROVIDER=claude dotnet run --project DeckFlow.CLI -- retag-legacy-bracket-content --db artifacts/content-kb.db --apply --expect-report retag-preview.json --report retag-apply.json
```

For Postgres, set `DECKFLOW_DATABASE_CONNECTION_STRING` and omit `--db` from both commands. `--connection-string` is an alternative when the environment variable is unset or blank. Without `--report`, each command writes a timestamped JSON file in the current directory.

Pass `--published-root <directory>` to preview to count Markdown files with a legacy bracket tag in their front matter whose typed key has no matching item in the database selection. These published-file gaps are out of scope for retagging. Without the option, the report leaves the gap count unset.

## Export and publish

- A classifier “drop” verdict is advisory. The apply report records it, distillation continues, and the item is kept.
- Each successful item's whole artifact is regenerated. The content-site-index row signature includes bracket tags and changes with the retag, so the next export treats the row as updated. The body hash changes only if the body text changes because hashing strips front matter.
- In Studio, open **Publish** and select **Export to private KB root** to update the published copies. Only approved entries are eligible. Restore unpublished entries on the **Published** page before exporting them again.

## Failed or cancelled apply

A failed item keeps its old database output and distill status, so its legacy tags leave it eligible for the next preview. If the database replacement fails, the regenerated artifact and content-site-index row can already be ahead of the database. Re-run preview and apply to bring them back into sync.

When Ctrl+C cancels apply, the apply report records the completed outcomes and sets `Cancelled` to `true`. A cancelled apply exits 1 if its report is saved and exits 2 if its report cannot be written. Check the report's `Cancelled` field and run a fresh preview before resuming.

| Exit code | Meaning |
| --- | --- |
| 0 | Preview report saved, or every apply item distilled. |
| 1 | An apply item failed or was not found, apply was cancelled, or the command encountered an operational error. |
| 2 | Request refused before any item ran, including a missing SQLite database, missing preview schema, a metered provider, a missing or invalid reviewed report (including duplicate typed keys), or conflicting arguments or report paths. The command does not create a missing SQLite database. This code also means the apply report could not be written. Check the database and any report at the destination. Items may already have been re-distilled if the failure occurred after the initial placeholder was written. |
