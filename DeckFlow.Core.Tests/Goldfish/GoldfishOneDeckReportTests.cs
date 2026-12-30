using System.Runtime.CompilerServices;
using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Protects the established text of the one-deck goldfish report.</summary>
public sealed class GoldfishOneDeckReportTests
{
    /// <summary>Compares the emitted one-deck report with its stored fixture.</summary>
    [Fact]
    public void OneDeckReportMatchesStoredReport()
    {
        GoldfishCard commander = Spell("Commander", 3) with
        {
            IsPermanent = true,
            IsCreature = true,
            Types = CardType.Creature,
            Power = 7,
            HasHaste = true,
        };
        GoldfishCard attacker = commander with { Name = "Attacker", Power = 8 };
        GoldfishCard firstPiece = attacker with { Name = "First Piece", Power = 3 };
        GoldfishCard lastPiece = Spell("Last Piece", 5);
        var combo = new GoldfishCombo([firstPiece.Name, lastPiece.Name]);
        GoldfishCard[] library = Enumerable.Repeat(Land, 39)
            .Concat(Enumerable.Repeat(attacker, 48))
            .Concat(Enumerable.Repeat(firstPiece, 6))
            .Concat(Enumerable.Repeat(lastPiece, 6)).ToArray();
        var deck = new GoldfishDeck([commander], library, [combo]);
        string path = FixturePath();
        bool record = Environment.GetEnvironmentVariable("GOLDFISH_RECORD") == "1";
        Assert.True(record || File.Exists(path), $"Missing stored one-deck report at {path}");

        GoldfishReport report = GoldfishSimulator.Run(deck, new() { Brackets = [3, 4, 5], Games = 300, Seed = 7 });
        PodResult[] pods = report.Pods.Concat(report.PacePods).ToArray();
        Assert.Contains(pods, pod => pod.Wins.Combo > 0);
        Assert.Contains(pods, pod => pod.Wins.Combat > 0);
        Assert.Contains(pods, pod => pod.SpellsCountered > 0);
        Assert.Contains(pods, pod => pod.CommanderRemovals > 0);
        Assert.Contains(pods, pod => pod.SweepersTaken > 0);

        string actual = Snapshot(report).ReplaceLineEndings("\n");
        if (record)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual);
            Assert.Fail($"recorded one-deck report at {path}");
        }

        Assert.Equal(File.ReadAllText(path).ReplaceLineEndings("\n"), actual);
    }

    /// <summary>Locates the stored report fixture used for comparison.</summary>
    private static string FixturePath([CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source)!, "Fixtures", "one-deck-report.json");
}
