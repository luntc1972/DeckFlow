# Cut Lab category-role calibration

Run from the repository root against the restored PostgreSQL copy on `127.0.0.1:5433`, database `deckflow`. Start a local DeckFlow Web host against the same copy and keep Cut Lab in `Legacy` while collecting baseline measurements. Use your existing local database authentication and an authorized agent API key for that host.

## Database query and execution plan

This script extracts the PostgreSQL statement from [CardCategoryRepository.BoardRoles.cs](../../DeckFlow.Core/Knowledge/CardCategoryRepository.BoardRoles.cs). It substitutes the PostgreSQL membership operator and binds the same parameters and defaults as the repository. The SQL body comes directly from `BuildBoardRoleSql` and `PostgresBoardRoleSql`. The fixture selection queries only build input lists.

```bash
python3 - <<'PY' > /tmp/category-role-calibration.sql
import re
from pathlib import Path

root = Path("DeckFlow.Core")
repository = (root / "Knowledge/CardCategoryRepository.BoardRoles.cs").read_text()
options = (root / "Knowledge/CategoryLookupOptions.cs").read_text()
canonicalizer = (root / "Reporting/CategoryCanonicalizer.cs").read_text()
category_filter = (root / "Reporting/CategoryFilter.cs").read_text()

population = repository.split('var population = $"""', 1)[1].split('"""', 1)[0]
postgres = repository.split('const string PostgresBoardRoleSql = """', 1)[1].split('"""', 1)[0]
query = population.replace("{membership}", "= ANY(@normalized)") + postgres
aliases = re.findall(r'\["([^"]+)"\] = "([^"]+)"', canonicalizer)
excluded = category_filter.split("ExcludedCategories = ", 1)[1].split("};", 1)[0]
generic = re.findall(r'"([^"]+)"', excluded)
assert aliases and generic

# .NET char.IsWhiteSpace includes these Unicode whitespace characters.
whitespace = "".join(chr(code) for code in range(0x10000)
                     if chr(code).isspace() and code not in range(0x1C, 0x20))

def quote(value):
    return "'" + value.replace("'", "''") + "'"

def array(values):
    return "ARRAY[" + ", ".join(map(quote, values)) + "]"

def number(source, name):
    return re.search(rf"\b{name}\b[^\n]*?= ([\d.]+);", source)[1]

def string_constant(source, name):
    return re.search(rf'\b{name}\b = "([^"]*)";', source)[1]

def prepare(name, board, names):
    parameters = {
        "normalized": ("text[]", names),
        "board": ("text", quote(board)),
        "MinimumDistinctDecks": ("integer", number(options, "MinimumDistinctDecks")),
        "MinimumRoleShare": ("double precision", number(options, "MinimumRoleShare")),
        "MaximumRolesPerCard": ("integer", number(options, "MaximumRolesPerCard")),
        "aliasKeys": ("text[]", array(key.lower() for key, _ in aliases)),
        "aliasValues": ("text[]", array(label.lower() for _, label in aliases)),
        "genericLabels": ("text[]", array(label.lower() for label in generic)),
        "whitespace": ("text", quote(whitespace)),
        "spaces": ("text", quote(" " * len(whitespace))),
        "MinimumLabelLength": ("integer", number(category_filter, "MinimumLabelLength")),
        "MaximumLabelLength": ("integer", number(category_filter, "MaximumLabelLength")),
        "MaximumLabelWords": ("integer", number(category_filter, "MaximumLabelWords")),
        "JunkPunctuation": ("text", quote(string_constant(category_filter, "JunkPunctuation"))),
        "JunkEllipsis": ("text", quote(string_constant(category_filter, "JunkEllipsis"))),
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
WITH maybe_counts AS (
    SELECT p.card_id, COUNT(DISTINCT s.deck_queue_id) AS decks
    FROM card_deck_totals p
    JOIN sources s ON s.id = p.source_id
    WHERE p.board = 'maybeboard' AND s.deck_queue_id IS NOT NULL
    GROUP BY p.card_id
    UNION ALL
    SELECT card_id, deck_count FROM card_deck_totals_archive WHERE board = 'maybeboard'
), candidates AS (
    SELECT c.normalized_card_name, SUM(m.decks) AS decks
    FROM maybe_counts m JOIN cards c ON c.id = m.card_id
    GROUP BY c.normalized_card_name
    ORDER BY decks DESC, c.normalized_card_name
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
psql -h 127.0.0.1 -p 5433 -d deckflow -X -v ON_ERROR_STOP=1 \
  -f /tmp/category-role-calibration.sql > /tmp/category-role-calibration.log
```

- Review the mainboard rows for **Sol Ring**, **Swords to Plowshares**, **Rhystic Study**, **Skullclamp**, and **Hardened Scales**. Use the returned role, numerator, and denominator to verify the share. Empty rows for a fixture mean it has no qualifying role. The defaults are five distinct decks, 15% of board appearances, and at most three roles.
- Pick a card with a qualifying row from the maybeboard results and record its normalized name. Use the exact same card for the mainboard and maybeboard requests below. If the restored dataset yields no qualifying maybeboard candidate, record the missing fixture and use the controlled SQLite and PostgreSQL board-isolation tests for that assertion.
- Verify the hot batch size is 100. Record the plan, buffers, execution time, the following execution's wall time and returned row count. The scan that chooses the input list runs before timing starts.

The 2026-12-12 restored-copy census found 23 linked rows with `deck_count > 1`. If subsequently archived, one of those rows can contribute more than one vote to its archive total.

## Compare coverage, roles, and host cost

Set `CALIBRATION_WEB_URL` to the running local Web host's base URL. Set `CALIBRATION_MAYBE_CARD` to the chosen fixture and use the authorized agent key when prompted. The API requests do their own lookup regardless of the Cut Lab mode.

```bash
export CALIBRATION_WEB_URL
export CALIBRATION_MAYBE_CARD
python3 - <<'PY'
import csv
import getpass
import json
import os
from time import perf_counter
from urllib.request import Request, urlopen

base = os.environ["CALIBRATION_WEB_URL"].rstrip("/") + "/api/category-knowledge/"
fixture = os.environ["CALIBRATION_MAYBE_CARD"]
key = getpass.getpass("Local DeckFlow agent key: ")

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

- Review role additions and removals as well as coverage. The output keeps the raw legacy labels and board-role counts so you can distinguish spelling and alias changes from actual role changes. Verify cards without qualifying roles still receive their expected heuristic roles in Cut Lab.
- Record peak working set for an isolated, warmed Web process around the 100-card requests. On Linux, record `VmHWM` from `/proc/<web-pid>/status` before and after. On Windows, record `PeakWorkingSet64` from `Get-Process -Id <web-pid>` before and after. These process high-water marks include earlier work, so start an isolated instance for the measurement.
- Save the fixture output, coverage and role differences, hot-query plan, row count, wall times, and peak working set with the calibration decision. Keep the default until the lead accepts the results.

## Enable or roll back

Set Web configuration `CutLab:CategoryLookup:Mode` to `BoardRole`, or set `CutLab__CategoryLookup__Mode=BoardRole` in the Web process environment, then restart the host. Load the same Cut Lab pool again and compare assigned roles and fallback behavior. Remove the setting or set it to `Legacy` and restart to return to the default.

In `BoardRole` mode, Cut Lab excludes commanders from the crowd lookup and uses heuristic roles for them. Include commanders in the calibration comparison.
