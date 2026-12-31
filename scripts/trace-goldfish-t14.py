"""Verify all nine T14 timing controls without touching the current simulator.

Run python3 scripts/trace-goldfish-t14.py from a checkout with both commits
and a restored .NET 10 package cache. --print emits the trace for review.
"""
import difflib
import io
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
CORE = "81bfdb346dfa6e84d2e3ea5152016c375950057d"
PROBE = "2626202853113705d123e57f41402a18cbc50c0a"
FIXTURE = ROOT / "DeckFlow.Core.Tests/Goldfish/Fixtures/stack-t14-events.txt"


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT)


def prepare(work):
    archive = git("archive", "--format=zip", CORE, "Directory.Build.props", "DeckFlow.Core")
    with ZipFile(io.BytesIO(archive)) as source:
        source.extractall(work)
    doc = git("show", f"{PROBE}:docs/goldfish-stack-evaluation.md").decode()
    blocks = dict(re.findall(r"^```([\w-]+)\n(.*?)^```$", doc, re.M | re.S))
    runner = work / "Probe"
    runner.mkdir()
    project = blocks["xml"]
    # Reference the scratch assembly even when a newer build exists in the worktree.
    project = project.replace("DeckFlow.Core.dll", "../DeckFlow.Core/bin/Release/net10.0/DeckFlow.Core.dll")
    (runner / "Trial.csproj").write_text(project, encoding="utf-8")
    # A finished game can check its outcome again after the callback returns.
    # Delimit observations so cleanup cannot leak into the next game's row.
    boundary = "if (game.Turn != 1) return;"
    program = blocks["csharp"].replace(boundary, boundary + ' Console.WriteLine("@BEGIN");')
    # Keep the original eight rows, then replay only the lethal queued variant.
    start = program.index("foreach (var life")
    end = program.index("GoldfishCard Listener", start)
    variant = blocks["csharp-variant"].replace("var kambal", "var queued")
    extra = (program[start:end].replace("2, 3 }", "2 }").replace("false, true", "true")
             .replace("Deck(kambal,", "Deck(queued,").replace('($"life=', '($"queued life='))
    (runner / "Program.cs").write_text(program + variant + extra, encoding="utf-8")


def instrument(work):
    # Credit is T14's early success statistic. Countered is the actual disposition.
    points = {
        "GoldfishPlayer.cs": [
            ("SpellsCastThisTurn++;", "cast s{((TableGame.Seat)Driver).Position}#{id}"),
            ("Board.Add(permanent);", "enter s{((TableGame.Seat)Driver).Position}#{id}"),
            ("Board.Add(land);", "land s{((TableGame.Seat)Driver).Position}#{id}"),
            ("TableGame.FinishAnsweredSpell(this, id);", "countered s{((TableGame.Seat)Driver).Position}#{id}"),
        ],
        "TableAnswers.cs": [
            ("caster.SpellsCountered++;", "credit s{seat.Position}->s{caster.Position}"),
        ],
        "TableGame.cs": [
            ("seat.Life += change.Amount;", "life s{change.Seat} {change.Amount:+0;-0;0}={seat.Life}"),
            ("_lastLoss = seat.Loss = new TableLoss(cause, source, 1);", "loss s{seat.Position} {cause} by s{source}"),
            ("Winner = survivor;", "finish s{survivor?.Position}"),
        ],
    }
    for filename, events in points.items():
        path = work / "DeckFlow.Core/Goldfish" / filename
        source = path.read_text(encoding="utf-8")
        turn = {"GoldfishPlayer.cs": "Driver.Turn", "TableAnswers.cs": "seat.Game.Turn", "TableGame.cs": "Turn"}[filename]
        for statement, event in events:
            trace = f'if ({turn} == 1) Console.WriteLine($"@{event}");'
            # Anchor to a whole statement so e.g. NoncreatureSpellsCastThisTurn cannot match.
            pattern = rf"^([ ]*){re.escape(statement)}$"
            source, count = re.subn(pattern, rf"\g<0>\n\1{trace}", source, flags=re.M)
            if count != 1:
                raise SystemExit(f"Expected one matching statement in {filename} for {statement}")
        path.write_text(source, encoding="utf-8")


def execute(work, dotnet):
    # Resolve packages only from the local cache. Never contact a feed.
    for project in ("DeckFlow.Core", "Probe"):
        result = subprocess.run(
            [dotnet, "build", "-c", "Release", "-nologo", "-v:q", "-clp:ErrorsOnly",
             "-nodeReuse:false", "-p:NuGetAudit=false", "-p:RestoreSources=."],
            cwd=work / project, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        if result.returncode:
            raise SystemExit(result.stdout[:1400])
    output = subprocess.check_output([dotnet, "bin/Release/net10.0/DeckFlow.Core.Tests.dll"],
                                     cwd=work / "Probe", text=True)
    rows = []
    events = None
    for line in output.splitlines():
        if line == "@BEGIN":
            events = []
        elif events is not None:
            if line.startswith("@"):
                events.append(line[1:])
            else:
                rows.append((line, events))
                events = None
    return rows


def verify(work, dotnet):
    prepare(work)
    control = [row for row, _ in execute(work, dotnet)]
    instrument(work)
    outcomes = []
    records = [f"T14 {CORE} probe {PROBE} seed 7 turn 1",
               "sN#M = seat N, card M. Credit records T14's early counter statistic.",
               "Each outcome is followed by events through return from the cast.", ""]
    for line, events in execute(work, dotnet):
        if not events or not events[0].startswith("enter "):
            raise SystemExit(f"Missing or misaligned trace for {line}")
        records.extend([line, " > ".join(events), ""])
        outcomes.append(line)
    if len(control) != 9 or outcomes != control:
        raise SystemExit("Instrumentation changed the nine baseline outcomes")
    return "\n".join(records)


def main():
    if sys.argv[1:] not in ([], ["--print"]):
        raise SystemExit("Usage: python3 scripts/trace-goldfish-t14.py [--print]")
    dotnet = shutil.which("dotnet.exe") or shutil.which("dotnet")
    if not dotnet:
        raise SystemExit("A .NET SDK supporting net10.0 is required")
    parent = None
    if sys.platform == "linux" and dotnet.endswith(".exe"):
        # Windows dotnet cannot build in WSL's /tmp.
        windows = subprocess.check_output(["cmd.exe", "/d", "/c", "echo", "%TEMP%"], text=True).strip()
        parent = subprocess.check_output(["wslpath", "-u", windows], text=True).strip()
    with tempfile.TemporaryDirectory(dir=parent, prefix="deckflow-t14-") as folder:
        actual = verify(Path(folder), dotnet)
    if sys.argv[1:] == ["--print"]:
        print(actual, end="")
        return
    expected = FIXTURE.read_text(encoding="utf-8")
    if actual != expected:
        diff = difflib.unified_diff(expected.splitlines(True), actual.splitlines(True),
                                    fromfile=str(FIXTURE), tofile="replay")
        raise SystemExit("".join(diff))
    print("9/9 uninstrumented outcomes preserved, 9/9 ordered traces matched.")


if __name__ == "__main__":
    main()
