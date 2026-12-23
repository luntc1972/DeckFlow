# Cut Lab category-role calibration

Run from the repository root against the restored PostgreSQL copy on `127.0.0.1:5433`, database `deckflow`. Start a local DeckFlow Web host against the same copy and keep Cut Lab in `Legacy` while collecting baseline measurements. Set `DECKFLOW_DATABASE_PROVIDER`, `DECKFLOW_DATABASE_CONNECTION_STRING`, and `DECKFLOW_AGENT_API_KEY` in the Web host environment. Use your existing local database authentication and an authorized agent key.

## Rebuild the PostgreSQL summary

The rebuild also refreshes published card category deck counts and card deck totals.

Run a board-role summary rebuild before collecting PostgreSQL measurements. In Web, open **Admin → Harvest**, confirm and select **Rebuild board-role summary**, then wait for **Succeeded** in the recent build history. A Core maintenance harness can reserve the transaction with `CategoryKnowledgeRepository.BeginBoardRoleSummaryBuildAsync` and pass the returned handle to `RunBoardRoleSummaryBuildAsync`. Check for a `Succeeded` outcome and confirm that its build id is the current generation. Measure initial publication only on a database where `board_role_summary_current` has no row. Rebuild again to measure replacement. A restored copy with a current generation can measure replacement only. There is no documented operational reset.

The rebuild reads live and archived facts from the repeatable-read snapshot taken when it acquires the advisory lock. Subsequent harvest, archive, and restore commits appear in the next successful rebuild. For a restored copy, record whether the non-deck card fact purge was applied and whether the summary was rebuilt afterward. A failed or cancelled attempt leaves the previous generation available.
Each deck range reads only its own sources' presence and observation rows. Deck range statements disable nested loops to avoid a nested-loop presence match. The per-source lateral reads still run.
The rebuild processes 10,000 decks per range, with a 300-second timeout per range command, a 1,800-second timeout per label normalization, archive, or publish command, and a 60-minute overall deadline. Smaller ranges limit work per command on the production database with 0.1 CPU and 256 MB of memory. Longer timeouts give range processing and rebuild-wide work time to finish.

Web rebuild admission assumes a single web host. Scheduled harvest skips a slot while a rebuild is active, and manual harvest starts are refused. A restarted rebuild starts from the first range. SQLite uses the live lookup and does not offer a rebuild.

The nightly trigger is disabled by default. In PostgreSQL deployments, use **Admin → Harvest → Board-role rebuild schedule** to enable it and choose a UTC hour. Saves take effect on the next scheduler check without a restart. The first database seed uses `Harvest__BoardRoleSummary__Enabled` and `Harvest__BoardRoleSummary__UtcHour` (defaults are disabled and 03:00 UTC). Subsequent changes come from the saved schedule. Enabling the trigger or changing the hour while it is enabled makes the next scheduled hour the first eligible slot. Disabling the trigger lets any active rebuild finish. On startup and each minute, the host checks the most recent eligible UTC slot. A successful manual build in that slot satisfies it. Refused or failed attempts can retry after `Harvest__BoardRoleSummary__RetryDelayMinutes`, which defaults to 15 minutes. Failed builds have no attempt limit. Harvest slots are skipped while a rebuild runs, so repeated timeouts can occupy about 60 of every 75 minutes with the default delay. Disable the schedule if builds keep failing.

Capture the following before and after each build in separate autocommit sessions. Compare changes in the cumulative temp counters while the restored copy is otherwise idle.

```sql
SELECT b.build_id, b.status, b.started_utc, b.ended_utc,
       b.ended_utc - b.started_utc AS elapsed,
       b.ranges_done, b.ranges_total, b.role_rows, b.presence_rows,
       b.build_id = p.generation AS is_current, b.error_text
FROM board_role_summary_builds AS b
LEFT JOIN board_role_summary_current AS p ON p.singleton
ORDER BY b.ended_utc DESC
LIMIT 10;

SELECT temp_files, temp_bytes, pg_size_pretty(temp_bytes) AS temp_size, stats_reset
FROM pg_stat_database
WHERE datname = current_database();

SELECT name, pg_size_pretty(pg_total_relation_size(to_regclass(name))) AS total_size
FROM (VALUES ('board_role_summary_roles'), ('board_role_summary_presence'),
             ('board_role_summary_current'), ('board_role_summary_builds')) AS summary(name);

SELECT pg_size_pretty(pg_database_size(current_database())) AS database_size;
SHOW data_directory;
SHOW temp_tablespaces;
```

Record wall time around the rebuild call and timestamps from heartbeats to estimate how long each command ran. `pg_stat_statements` requires preloading through `shared_preload_libraries` and creating the extension in the calibration database. It was not preloaded on the 2026-12-13 logical restore. Without it, use rebuild wall time, heartbeats, and database temp counter deltas, and use the lookup `EXPLAIN (ANALYZE, BUFFERS)` below for query timing. If `pg_stat_statements` is available, compare `calls`, `total_exec_time`, `max_exec_time`, and `temp_blks_written` from before and after the run. Inspect statements that mention `board_role_summary_accumulator` or `board_role_summary_labels` for rebuild costs. Multiply temp blocks by `current_setting('block_size')::bigint` for bytes. Check filesystem free space with `df -h` on the host for the data directory and any configured temporary tablespaces. Allow room for the accumulator, sort spills, WAL, and both generations during publication. Deleted generation rows remain part of the on-disk relation size until PostgreSQL can reclaim or reuse the space.

## Database query and execution plan

This script extracts the PostgreSQL summary statement and ranking from [CardCategoryRepository.BoardRoles.cs](../../DeckFlow.Core/Knowledge/CardCategoryRepository.BoardRoles.cs) and binds the same parameters and defaults as the repository. The fixture selection queries build input lists before timing the lookup.

```bash
python3 - <<'PY' > /tmp/category-role-calibration.sql
import re
from pathlib import Path

root = Path("DeckFlow.Core")
repository = (root / "Knowledge/CardCategoryRepository.BoardRoles.cs").read_text()
options = (root / "Knowledge/CategoryLookupOptions.cs").read_text()
def sql_constant(name):
    return repository.split(f'const string {name} = """', 1)[1].split('"""', 1)[0]

query = sql_constant("PostgresBoardRoleSummaryLookupSql") + sql_constant("PostgresRankBoardRolesSql")

def quote(value):
    return "'" + value.replace("'", "''") + "'"

def array(values):
    return "ARRAY[" + ", ".join(map(quote, values)) + "]"

def number(source, name):
    return re.search(rf"\b{name}\b[^\n]*?= ([\d.]+);", source)[1]

def prepare(name, board, names):
    parameters = {
        "normalized": ("text[]", names),
        "board": ("text", quote(board)),
        "MinimumDistinctDecks": ("integer", number(options, "MinimumDistinctDecks")),
        "MinimumRoleShare": ("double precision", number(options, "MinimumRoleShare")),
        "MaximumRolesPerCard": ("integer", number(options, "MaximumRolesPerCard")),
    }
    positions = {key: index for index, key in enumerate(parameters, 1)}
    assert set(re.findall(r"@(\w+)", query)) == positions.keys()
    statement = re.sub(r"@(\w+)", lambda match: f"${positions[match[1]]}", query)
    print(f"PREPARE {name} ({', '.join(kind for kind, _ in parameters.values())}) AS {statement};")
    return f"EXECUTE {name} ({', '.join(value for _, value in parameters.values())});"

staples = ["sol ring", "swords to plowshares", "rhystic study", "skullclamp", "hardened scales"]
print("SET standard_conforming_strings = on;")
print(prepare("fixture_roles", "mainboard", array(staples)))
print(r"""
WITH candidates AS (
    SELECT c.normalized_card_name, p.decks
    FROM board_role_summary_current g
    JOIN board_role_summary_presence p ON p.generation = g.generation
    JOIN cards c ON c.id = p.card_id
    WHERE p.board = 'maybeboard'
    ORDER BY p.decks DESC, c.normalized_card_name
    LIMIT 100
)
SELECT ARRAY(SELECT normalized_card_name FROM candidates) AS maybe_names
\gset
""")
print(prepare("maybe_roles", "maybeboard", ":'maybe_names'::text[]"))
print(r"""
CREATE TEMP TABLE calibration_hot_names AS
WITH staples AS (
    SELECT unnest(ARRAY['sol ring', 'swords to plowshares', 'rhystic study', 'skullclamp', 'hardened scales']) AS name
), ranked AS (
    SELECT c.normalized_card_name AS name, SUM(s.observation_rows::bigint + s.archived_rows) AS observations
    FROM card_category_summary s JOIN cards c ON c.id = s.card_id
    WHERE c.normalized_card_name NOT IN (SELECT name FROM staples)
    GROUP BY c.normalized_card_name
    ORDER BY observations DESC, c.normalized_card_name
    LIMIT 95
)
SELECT name FROM staples UNION ALL SELECT name FROM ranked;
\copy (SELECT name FROM calibration_hot_names ORDER BY name) TO '/tmp/category-role-hot-names.csv' CSV
SELECT array_agg(name ORDER BY name) AS hot_names, count(*) AS hot_count FROM calibration_hot_names
\gset
\echo Hot batch size: :hot_count
\timing on
""")
hot = prepare("hot_roles", "mainboard", ":'hot_names'::text[]")
print("EXPLAIN (ANALYZE, BUFFERS) " + hot)
print(hot)
PY
psql -h '<postgres-host>' -p '<postgres-port>' -U '<postgres-user>' -d '<postgres-database>' -X -v ON_ERROR_STOP=1 \
  -f /tmp/category-role-calibration.sql > /tmp/category-role-calibration.log
```

Replace the connection placeholders with the restored copy's connection details. Run `psql` in the same client environment as the Python scripts. `\copy` writes `/tmp/category-role-hot-names.csv` to the client filesystem, where the comparison script reads it.

- Review the mainboard rows for **Sol Ring**, **Swords to Plowshares**, **Rhystic Study**, **Skullclamp**, and **Hardened Scales**. Use the returned role, numerator, and denominator to verify the share. Empty rows for a fixture mean it has no qualifying role. The API route defaults are five distinct decks, 15% of board appearances, and at most three roles.
- Pick a card with a qualifying row from the maybeboard results and record its normalized name. Use the exact same card for the mainboard and maybeboard requests below. If the restored dataset yields no qualifying maybeboard candidate, record the missing fixture and use the controlled SQLite and PostgreSQL board-isolation tests for that assertion.
- Verify the hot batch size is 100. Record the plan, buffers, execution time, the following execution's wall time and returned row count. The scan that chooses the input list runs before timing starts.

The 2026-12-12 restored-copy census found 23 linked rows with `deck_count > 1`. If subsequently archived, one of those rows can contribute more than one vote to its archive total.

## Compare coverage, roles, and host cost

Set `CALIBRATION_WEB_URL` to the running local Web host's base URL. Set `CALIBRATION_MAYBE_CARD` to the chosen fixture and export `DECKFLOW_AGENT_API_KEY` with the authorized key in the comparison script's environment. The API requests do their own lookup regardless of the Cut Lab mode.

```bash
export CALIBRATION_WEB_URL
export CALIBRATION_MAYBE_CARD
python3 - <<'PY'
import csv
import json
import os
from time import perf_counter
from urllib.request import Request, urlopen

base = os.environ["CALIBRATION_WEB_URL"].rstrip("/") + "/api/category-knowledge/"
fixture = os.environ["CALIBRATION_MAYBE_CARD"]
key = os.environ["DECKFLOW_AGENT_API_KEY"]

def lookup(route, **body):
    request = Request(base + route, data=json.dumps(body).encode(), headers={
        "Content-Type": "application/json",
        "X-DeckFlow-Agent-Key": key,
    })
    started = perf_counter()
    with urlopen(request, timeout=30) as response:
        result = json.load(response)
    return result, (perf_counter() - started) * 1000

def compare(names):
    legacy, _ = lookup("categories-for-names", names=names,
                       minimumObservationShare=0.15, maximumCategoriesPerCard=3)
    board_roles, milliseconds = lookup("board-roles-for-names", names=names, board="mainboard")
    print(json.dumps({
        "cards": len(names),
        "legacyCoverage": sum(bool(legacy.get(name)) for name in names),
        "boardRoleCoverage": sum(bool(board_roles.get(name)) for name in names),
        "boardRoleRows": sum(map(len, board_roles.values())),
        "boardRoleWallMs": round(milliseconds, 1),
    }))
    for name in names:
        old = legacy.get(name, [])
        new = [role["canonicalRole"] for role in board_roles.get(name, [])]
        if len(names) <= 6 or {tag.casefold() for tag in old} != set(new):
            print(json.dumps({"card": name, "legacy": old, "mainboardRoles": board_roles.get(name, [])}))

compare(list(dict.fromkeys([
    "Sol Ring", "Swords to Plowshares", "Rhystic Study", "Skullclamp", "Hardened Scales", fixture,
])))
maybe, _ = lookup("board-roles-for-names", names=[fixture], board="maybeboard")
print(json.dumps({"maybeboard": maybe}))
with open("/tmp/category-role-hot-names.csv", newline="") as source:
    hot_names = [row[0] for row in csv.reader(source)]
assert len(hot_names) == len(set(hot_names)) == 100
compare(hot_names)
PY
```

- Review role additions and removals as well as coverage. The output keeps the raw legacy labels and board-role counts so you can distinguish spelling and alias changes from actual role changes.
- Record peak working set for an isolated, warmed Web process around the 100-card requests. On Linux, record `VmHWM` from `/proc/<web-pid>/status` before and after. On Windows, record `PeakWorkingSet64` from `Get-Process -Id <web-pid>` before and after. These process high-water marks include earlier work, so start an isolated instance for the measurement.
- Save the fixture output, coverage and role differences, hot-query plan, row count, wall times, and peak working set with the calibration decision. Pass/fail thresholds are an owner decision still pending. Keep the default until the lead accepts the results.

Before per-deck range reads, rebuilds on the unthrottled local copy restored on 2026-12-13 took 129–150 s, wrote about 2.65 GB of temp per build, and generated 0.72–0.80 GB of WAL. The roles table grew from 421 to 700 MiB across two replacement rebuilds. Publication inserts the new generation, switches the pointer, and deletes the previous generation's rows in the same transaction. Vacuum can make the space occupied by deleted rows reusable within the table. Returning space to the filesystem generally requires a rewrite.

The rebuild inserts role rows in `card_id, board, category` order so that each card's rows are stored together. An existing generation keeps its old row order until the next successful rebuild, so run one after deploying this change. On the 2026-12-22 local copy, a 25-card lookup took 13–16 ms on repeat runs after an ordered rebuild. The first lookup took 136 ms because it also read past the previous generation's deleted rows.

Legacy and board-role lookups each covered 100% of the 6 fixtures and 100 hot cards, with 0 role differences. The hot lookup took 93.8 ms DB-side and 66–128 ms over HTTP. Web working set increased by about 3.9 MB. The summary contained 59,016 card-boards with one role, 535 with two, and 7 with three.

## Enable or roll back

Set Web configuration `CutLab:CategoryLookup:Mode` to `BoardRole`, or set `CutLab__CategoryLookup__Mode=BoardRole` in the Web process environment, then restart the host. Load the same Cut Lab pool again and compare assigned roles and fallback behavior. Remove the setting or set it to `Legacy` and restart to return to the default.

In `BoardRole` mode, Cut Lab keeps a role when at least `CutLab:CategoryLookup:MinimumRoleShare` of the mainboard decks holding the card carry that role. Set `CutLab__CategoryLookup__MinimumRoleShare` in the environment to a fraction from 0 to 1. The default is 0.12, and an invalid value stops the host at startup. The API route's default remains 0.15. On the 2026-12-23 local copy, compared with Legacy, 13 of 6,000 sampled cards changed Cut Lab role at 15%, and nine ended with no role. At 12%, 15 cards changed role, six ended with no role, and two previously role-less cards gained one.

In `BoardRole` mode, Cut Lab looks up commanders using `mainboard` evidence like every other card in the working pool, and a commander falls back to heuristic roles only when it has no qualifying evidence. This lookup includes opted-in sideboard and maybeboard cards. The script’s `maybeboard` request checks API board isolation separately. The comparison script's fixture and hot-card lists do not cover the commander and heuristic fallback checks. With `BoardRole` enabled, use a separate name list and Cut Lab pool that include a designated commander with a qualifying board role and a card without one. Verify in Cut Lab that the commander shows its crowd role and the other card its heuristic role.
