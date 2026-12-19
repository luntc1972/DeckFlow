# Purge non-deck card facts

Run this maintenance command to remove stored category facts for eligible tokens, emblems, and art-series cards. Use a CLI build that ships the purge command and both lists. The production apply is run by the owner.

## Production sequence

T1 deployed -> suspend Render web service -> dry run -> owner reviews report -> apply with `--expect-report` -> resume web -> `RebuildBoardRoleSummary` admin operation (Postgres only).

1. Confirm T1's Archidekt category filter is deployed so harvest and URL import do not recreate the facts after the purge.
2. Open the DeckFlow web service in the Render Dashboard, go to **Settings**, and use the suspend action at the bottom of the service settings. Verify the service shows **Suspended**. Stop any other Studio, CLI, or process that writes to this database. Keep the database running. You can also suspend the web service through the [Render Suspend Service API](https://api-docs.render.com/reference/suspend-service-1).
3. In the shell running the CLI, set `DECKFLOW_DATABASE_PROVIDER=Postgres` and load the target's Postgres connection string into `DECKFLOW_DATABASE_CONNECTION_STRING` from your secret store. Check the provider, host, and database printed by the command. The CLI rejects `--connection-string` when `DECKFLOW_DATABASE_CONNECTION_STRING` is non-blank. Run the dry run while the web service is suspended.

   ```bash
   dotnet run --project DeckFlow.CLI -- purge-non-deck-card-facts --dry-run --report purge-dry-run.json
   ```

   The dry run executes the purge transaction and rolls it back. The command lists other sessions on the same Postgres database. It refuses a client session or a session whose backend type is hidden. If it refuses, identify the sessions and stop any potential writer before retrying. Use `--allow-other-connections` only after the owner reviews the session list and confirms the remaining sessions cannot write during maintenance.
4. Have the owner review the exact JSON report. Check the eligible card IDs, skipped IDs and reasons, residual counts, per-table counts, and archive manifest changes. Keep both list files and the target fixed after the review.
5. With the web service still suspended, the owner applies using the reviewed report. Apply compares both list hashes and the eligible ID set inside its transaction and rolls back if either differs. Confirm the command reports `APPLIED` and save its report.

   ```bash
   dotnet run --project DeckFlow.CLI -- purge-non-deck-card-facts --apply --expect-report purge-dry-run.json --report purge-applied.json
   ```

   The command prints timestamped progress lines during dry run and apply. Expect long gaps during the fingerprint and archive-manifest phases on a remote database.

6. Open the suspended web service in the Render Dashboard, choose its resume action, and verify it is healthy. You can also use the [Render Resume Service API](https://api-docs.render.com/reference/resume-service-1).
7. On Postgres, open **Admin → Harvest** (`/Admin/Harvest`) and check **Confirm board-role summary rebuild**. Select **Rebuild board-role summary** and confirm the maintenance operation finishes successfully.

## SQLite

Stop all other writers before the dry run and keep them stopped through apply. SQLite has no session check. In a shell without `DECKFLOW_DATABASE_CONNECTION_STRING` set, use `--db` in both commands to select the existing file.

```bash
dotnet run --project DeckFlow.CLI -- purge-non-deck-card-facts --db path/to/category-knowledge.db --report purge-dry-run.json
dotnet run --project DeckFlow.CLI -- purge-non-deck-card-facts --db path/to/category-knowledge.db --apply --expect-report purge-dry-run.json --report purge-applied.json
```

## Troubleshooting

`Deck <id> has N live sources; refusing to archive` means the command aborted and rolled back the whole purge. Resolve the duplicate live source and rerun the purge.

## Regenerate the lists

Download the Scryfall Oracle Cards bulk file (`oracle_cards`) as a JSON array. Generate both lists into the same directory, then use that directory for both runs.

```bash
dotnet run --project DeckFlow.CLI -- generate-non-deck-card-lists --scryfall-bulk oracle-cards.json --out-dir purge-lists
```

Pass `--lists-dir purge-lists` on both dry run and apply. The default loads both files from the CLI's shipped `Knowledge/Data` directory. If the lists change after review, generate and review a fresh dry-run report.
