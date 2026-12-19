# RUNBOOK — Full database reset ("start over")

**Date:** 2026-05-24
**DB:** Render `dpg-d7oj8iugvqtc73fso0g0-a` (Postgres 18, `basic_256mb`).
**Authorized by:** user, 2026-05-24 (full reset — ALL tables, including `feedback`).
**Who runs it:** the user. Claude/Codex must NOT run this (production + destructive;
the Render MCP query tool is read-only anyway).

> ⚠️ **DESTRUCTIVE — irreversible.** This deletes ALL application data: harvested
> category cache, deck queue, harvest history, request metrics, feature flags, and
> **user feedback**. Take a backup first (Render dashboard → database → Backups, or
> `pg_dump`) before running anything here.

## Recommended sequencing

1. Take a backup and record any active feature flag overrides.
2. Stop the app and any other database writers, then reset the database (Step A).
3. Restart the app and verify the reset.
4. Re-harvest from scratch (Step B).

## Step A — Full reset

With the app stopped, drop and recreate the `public` schema.

```sql
-- Nuclear full reset. Run against the Render Postgres (psql / dashboard console).
-- Confirm you have a backup first.
DROP SCHEMA public CASCADE;
CREATE SCHEMA public;
GRANT ALL ON SCHEMA public TO deckflow_admin;
GRANT ALL ON SCHEMA public TO public;
```

Then **redeploy / restart** the Render service. Verify startup database validation
passes and use `\dt public.*` to check the startup-created tables, including the
harvest and request metrics tables. Open Admin → Feedback before checking that
`feedback` and `feedback_meta` exist.

### Alternative — truncate only (keeps schema/objects)

To keep the schema objects, inventory the target schema while the app and other
writers are stopped:

```sql
SELECT format('%I.%I', schemaname, tablename) AS table_name
FROM pg_tables
WHERE schemaname = 'public'
ORDER BY tablename;
```

Review the inventory and build one `TRUNCATE TABLE` statement listing every
existing application table by its schema-qualified name. Include
`card_category_archive`, `card_category_deck_archive`, `card_deck_totals_archive`,
`deck_category_archive_manifest`, and `processed_commander_summary` if present.
End the statement with `RESTART IDENTITY RESTRICT;`. It only catches an omitted
table that references a table being truncated through a foreign key. Most
application tables, including category cache and archive tables, have no foreign
keys, so an omitted table can retain rows. Use the reviewed inventory and check
every listed table for zero rows before restarting the app and following the
verification above.

## Step B — Re-harvest

Trigger a fresh Archidekt harvest from the admin UI (`/Admin/Harvest`) to repopulate
the category cache. The category pages read cache only — they will be empty until the harvest has run.

## Notes

- After reset, `EnsureSchemaAsync` creates the category-cache indexes on a clean DB,
  including the lowered-commander expression index. No out-of-band index build is needed.
- Feature flag initialization seeds the current defaults. Restore recorded active
  overrides after initialization.
