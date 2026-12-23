# Repair card identity collisions

Use `repair-card-identity-collisions` to re-queue processed live Archidekt decks whose stored observations use a token name on a real card's normalized key. The shipped spec covers `goblin`, `bat`, `rhino` and `illusion`. The command treats any observation name outside the spec's case-insensitive exact real-name list as a match. When a token and a real card share a category and board, a single observation stores the last name written. If the real name won and the deck has no other matching row, that deck is invisible to this repair.

The database owner runs production repair. Use a local copy for rehearsals. For Postgres, supply `DECKFLOW_DATABASE_CONNECTION_STRING` and set `DECKFLOW_DATABASE_PROVIDER=Postgres`. With those variables set, omit `--db` from the examples. Alternatively, supply `--connection-string` without the environment connection string. Check the printed provider, host and database each time. SQLite targets an existing file.

## Preview

Run the command while the service is online. Preview is read-only and is the default.

```sh
dotnet run --project DeckFlow.CLI -- repair-card-identity-collisions --db ./local-copy.db
```

Each matching key and board has separate counts of distinct eligible, pending and skipped decks, with a breakdown by skip reason. A deck can appear in more than one group. Review the commander and mainboard counts before applying. Harvest checks legality before filtering tokens from stored facts, so a mainboard token can contribute to a wrong-size result and a refresh can empty the deck. Eligibility requires a processed, unskipped queue row with no retention core hash and a linked live source with a matching observation.

## Apply

1. Suspend the web service and stop any Studio or CLI process connected to this database. Turning off the harvest schedule leaves already queued jobs, manual harvests, maintenance and admin URL imports able to write. An in-flight harvest can clear the repair's refresh request.
2. Apply against the previewed database with a new report destination.

   ```sh
   dotnet run --project DeckFlow.CLI -- repair-card-identity-collisions --db ./local-copy.db --apply --report ./collision-apply.json
   ```

   On Postgres, apply lists other database sessions and refuses if any may be clients. Review the list and stop remaining writers. Use `--allow-other-connections` only after establishing that the remaining sessions cannot write. The single transaction clears the matching decks' content hashes, requests refreshes, and updates the processed commander summary. It preserves insertion order. If the database commits and the report move fails, keep the staged report at the path printed by the CLI.
3. Resume the web service immediately after apply and retain the report. A second preview immediately after apply shows the re-queued decks as pending and zero eligible if the cohort stayed stable. The refresh queue competes with existing refresh requests, and bulk harvest still orders pending work by insertion time.

## Check the drain

Run the read-only outcome check against the same database until no report id is pending.

```sh
dotnet run --project DeckFlow.CLI -- repair-card-identity-collisions --db ./local-copy.db --check-outcome ./collision-apply.json
```

The check prints each re-queued id and totals by outcome. A pending queue row takes precedence even if its replacement already committed. The classes are `pending`, `archived on 404`, `failed`, `emptied for legality`, `repaired`, `clear, rewrite unconfirmed` and `not repaired`. A repaired result requires a completed unskipped deck, a live harvest after apply and no matching live row. The `clear, rewrite unconfirmed` class describes a processed, unskipped deck with no matching row and no evidence of a post-apply live harvest. It does not block the rebuild. The `not repaired` class means a matching row is still stored or the queue row is gone. Apply again to re-queue a deck that still has a matching row. Skip reasons, including fetch failures, are excluded from future applies.

When no report id is `pending` or `not repaired`, start the existing **RebuildBoardRoleSummary** admin operation on Postgres. A scheduled rebuild that starts before this check can publish a partially repaired state. The harvest replacement updates the category summary and qualified tables directly.

## Expected residue

A fetch failure such as a 403 can leave matching live rows on a now-skipped deck. A 404 with a manifest means the live deck was folded into the archive, including any colliding rows. Archive observations have no card names and are outside this repair, and the board-role rebuild still reads archived facts. A 404 without a manifest is a failed outcome. A legality rejection replaces the deck's live facts with empty content. Use the apply report outcome to track both kinds of removals after their live observations disappear.
