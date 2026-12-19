# Category fact width retirement

The freshly restored production copy measured **1,719 MB observation heap + 1,039 MB observation indexes** and **1,174 MB totals heap + 662 MB totals indexes**, about **4.6 GB** combined. Production measured **10.6 GiB** for the same tables. The comparison suggests about **6 GB** is reclaimable through a rewrite alone, such as `VACUUM FULL` or a repack-style operation. The spec estimates about **1.6 GiB** of column payload. Measure rewrite-only savings first, then measure the incremental savings from retiring columns before deciding whether to retire them.

## Additive deployment and rollback

Deploy the additive build when no harvest, maintenance run, or summary rebuild is active. If the `ADD COLUMN` for `sources.harvested_utc` hits PostgreSQL lock contention, let the startup retries finish. By default, each attempt waits up to one second for a lock, with a 60-second budget for scheduling retries. If retries are exhausted, wait for blocking activity to finish and redeploy.

Schema bootstrap adds nullable `sources.harvested_utc` with no default. Current writers continue writing both legacy columns and set the source timestamp in the same transaction. In **Admin → Harvest**, check **Confirm Source timestamp backfill** on the **Source timestamp backfill** form and submit it. The checked box posts `confirmed=true`. Source timestamp backfill can run before marker backfill, purge, and retention drain. Batches already committed stay committed, and sources without facts can remain null.

The additive deployment can roll back to the previous application while keeping the nullable column. In **Admin → Harvest**, select **Stop** and wait for the backfill to stop before redeploying. To continue after a stop or restart, submit **Source timestamp backfill** again. On redeploying the additive build after any legacy writer has run, reconcile source timestamps against the newest facts during a write pause. Legacy writers can make existing non-null stamps stale, and the maintenance operation only fills nulls. Investigate discrepancies before switching consumers.

On the 2026-12-13 logical restore, backfill took 64.35 s and updated 157,121 sources in 864 batches. Afterward, `sources_pending` was 0 and 0 source stamps differed from the newest fact timestamp. PostgreSQL stores `last_seen_utc` as text in both fact tables. Cast it to `timestamptz` before comparing timestamps or finding the newest fact.

On PostgreSQL, count sources with facts that still need a timestamp after backfill:

```sql
SELECT count(*) AS sources_pending
FROM sources s
WHERE s.harvested_utc IS NULL
  AND (EXISTS (SELECT 1 FROM card_category_observations o WHERE o.source_id = s.id)
       OR EXISTS (SELECT 1 FROM card_deck_totals t WHERE t.source_id = s.id));
```

## Reader and writer inventory

| Column | Readers | Writers and schema |
| --- | --- | --- |
| `card_category_observations.last_seen_utc`, `card_deck_totals.last_seen_utc` | `CardCategoryRepository.BackfillSourceHarvestedUtcBatchAsync` aggregates both tables. The application SQL census found no other production readers. Confirm external reporting and operational SQL with their owners. | `UpsertCategoryObservationAsync` writes observations on insert and update. `UpsertCardDeckTotalAsync` writes totals on insert and conflict update. Their entry points are `ReplaceSourceRowsAsync`, `PersistObservedCategoriesAsync`, `PersistUrlImportDeckAsync`, `PersistDeckCategoryBatchAsync`, `ReplaceDeckCategoryBatchAsync`, and `PersistCardDeckTotalsAsync`. |
| `card_category_observations.card_name` | `CardCategoryRepository.GetCategoryRowsForCardAsync` and `GetCategoryRowsForCommanderAsync` group and return fact names. `GetCommanderCategoryKnowledgeAsync` uses names in its distinct deck/card/category rows. `GetCategoryDeckMembershipForCommanderAsync` returns names in membership rows. | `UpsertCategoryObservationAsync` writes fact names on insert and update. It is called by the same entry points except `PersistCardDeckTotalsAsync`. `CategoryCacheSchema` defines all three legacy fact columns in both dialects. |

### Open blocker for column retirement: name parity

The 2026-12-13 logical restore had 0 missing cards and 450 mismatched observation rows across 33 name groups. Most were Archidekt token or placeholder names, including `_____ Goblin` (279 rows), `Monster // Virtuous` vs. `Monster // Sorcerer` (46), `Start Your Engines! // Max Speed` (30), `Rhino-`, `Bat-`, and double-faced tokens of the form `X // X`. Real-card examples included `Sol Ring // Sol Ring` and `Rampant, Growth`. Acceptance criteria are an owner decision still pending, including whether to exclude or remap token and placeholder rows. Keep column retirement parked until the owner decides and the agreed behavior is verified.

Verify PostgreSQL name parity on the restored copy and after the production write pause. Use the exact-name comparison because spelling and case can affect grouping and displayed results.

```sql
SELECT count(*) AS observation_rows,
       count(*) FILTER (WHERE c.id IS NULL) AS missing_cards,
       count(*) FILTER (WHERE c.id IS NOT NULL
                        AND o.card_name COLLATE "C" IS DISTINCT FROM c.display_name COLLATE "C") AS name_mismatches
FROM card_category_observations o
LEFT JOIN cards c ON c.id = o.card_id;

SELECT o.card_id, o.card_name, c.display_name, count(*) AS affected_rows
FROM card_category_observations o
LEFT JOIN cards c ON c.id = o.card_id
WHERE c.id IS NULL OR o.card_name COLLATE "C" IS DISTINCT FROM c.display_name COLLATE "C"
GROUP BY o.card_id, o.card_name, c.display_name
ORDER BY affected_rows DESC, o.card_id
LIMIT 100;
```

Treat any missing cards or mismatches as a blocker until the intended name and grouping behavior is agreed and verified. Compare category detail, commander aggregates and membership, observation and presence counts, archive and restore, skip and retry, and failure rollback. Compare the supported SQLite paths before retiring columns there. Row timestamps can differ within a source after append-style writes. Confirm all consumers accept the latest source-level instant before retiring row timestamps.

## PostgreSQL measurement

Record these snapshots before and after each stage and sample temporary disk and WAL during the run from a separate connection. Keep the output, elapsed times, service downtime, and peak volume usage for each table and stage. Compare values in bytes before converting units.

```sql
SELECT rel,
       pg_relation_size(rel) AS heap_bytes,
       pg_table_size(rel) AS table_with_toast_bytes,
       pg_indexes_size(rel) AS index_bytes,
       pg_total_relation_size(rel) AS total_bytes
FROM (VALUES ('card_category_observations'::regclass),
             ('card_deck_totals'::regclass)) AS facts(rel);

SELECT pg_database_size(current_database()) AS database_bytes;
SELECT temp_files, temp_bytes, stats_reset
FROM pg_stat_database
WHERE datname = current_database();

SELECT name, size, modification FROM pg_ls_tmpdir() ORDER BY size DESC;
SELECT pg_current_wal_insert_lsn() AS wal_lsn, wal_bytes, stats_reset FROM pg_stat_wal;
SELECT coalesce(sum(size), 0) AS retained_wal_bytes FROM pg_ls_waldir();

-- Replace the example LSN with the measured start LSN for this stage.
SELECT pg_wal_lsn_diff(pg_current_wal_insert_lsn(), '0/0'::pg_lsn) AS wal_generated_bytes;
```

Use the PostgreSQL storage dashboard or `df` on the data, WAL, and temp tablespace volumes for peak usage and available capacity. `pg_ls_tmpdir()` covers the default temp location. Call `pg_ls_tmpdir(tablespace_oid)` for configured temp tablespaces where permitted. Use database temp counter deltas and actual volume usage to measure temporary activity and peak space. During the 2026-12-13 logical-restore rehearsal, `pg_ls_tmpdir()` samples showed 0 bytes during `VACUUM FULL` while `pg_stat_database.temp_bytes` rose by about 1.8 GB. WAL figures are cluster-wide. Use an otherwise idle clone for comparisons and track replication lag and WAL retention during any production operation.

1. Record the production baseline with the size queries. A logical restore is already compact. On 2026-12-13, rewrite-only `VACUUM FULL` reclaimed 1,097,728 bytes total on the logical restore (524,288 from observations and 573,440 from totals). Use its timing and peak-space figures as rehearsal references. Measuring production reclaim requires a disposable physical clone or storage snapshot that retains production bloat.
2. **Rewrite-only stage.** With writes paused on the disposable clone, run the following commands individually outside a transaction. Measure before and after each. This establishes the compact baseline while retaining both legacy columns.

   ```sql
   VACUUM (FULL, ANALYZE) card_category_observations;
   VACUUM (FULL, ANALYZE) card_deck_totals;
   ```

   On the 2026-12-13 logical restore, observations took 35.3 s and used 2.78 GB of WAL, 3.47 GB of peak extra volume space, and 1.83 GB of temp writes. Totals took 23.3 s and used 1.86 GB of WAL, 2.26 GB of peak extra volume space, and 0.93 GB of temp writes.

3. **Column-retirement stage, parked.** First deploy and verify a compatible build on the clone. Move name reads to `cards.display_name`, validate equivalent results, retire the timestamp backfill once complete, and remove legacy-column writes, schema definitions, and test dependencies. Pause all app writers and prevent old binaries from starting. Take a backup and rehearse restoration. Drop the legacy columns on the clone only, then rewrite again with the same vacuum commands and repeat the measurements.

   ```sql
   BEGIN;
   SET LOCAL lock_timeout = '2s';
   ALTER TABLE card_category_observations DROP COLUMN last_seen_utc, DROP COLUMN card_name;
   ALTER TABLE card_deck_totals DROP COLUMN last_seen_utc;
   COMMIT;
   ```

4. Compare rewrite-only bytes reclaimed with the additional bytes reclaimed by column retirement. Review measured lock and outage durations, WAL generated and retained, and peak space against production headroom. Plan a separate approved maintenance window for any production work. `VACUUM FULL` takes an exclusive lock and needs working space while the old relation still exists. A logical drop alone leaves the old payload on disk.

## Restore after retirement

Before destructive work, pause writers and take a restorable backup of the additive-stage database. Record the application release, backup location, restore point, expected owner and grants, and row-count baselines. Use the managed snapshot/PITR workflow or a custom-format dump with the matching PostgreSQL client. Rehearse on an isolated target with the required roles and extensions provisioned.

```bash
pg_dump --format=custom --file=deckflow-additive.dump "$SOURCE_DATABASE_URL"
pg_restore --list deckflow-additive.dump
pg_restore --exit-on-error --single-transaction --dbname="$EMPTY_RESTORE_DATABASE_URL" deckflow-additive.dump
```

If the retirement DDL is still in its transaction, roll it back. After it commits, restore to an empty database or a separate managed restore target at the recorded restore point. Recreating empty columns cannot recover fact names or per-row timestamps. Keep writers paused while validating the restored schema, row counts and timestamp/name parity, and exercise harvest and representative category reads with the additive release. Point the additive release at the verified restore and resume writes. Reconcile any writes accepted after the restore point before reopening traffic. Preserve the original database until the recovery is verified.
