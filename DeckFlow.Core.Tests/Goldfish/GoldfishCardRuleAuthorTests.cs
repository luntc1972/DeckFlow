using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using Xunit;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishCardRuleAuthorTests
{
    // A real Oracle entry outside the three pilot cards. The default catalog must not own it.
    private const string Line = "When this creature enters, you may search your library for an artifact creature card, reveal it, put it into your hand, then shuffle.";

    [Fact]
    public void Load_NewCardOnSameBuild_OnlySelectedSnapshotSearchesForMatchingCard()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(folder.FullName, "summoner.json");
            var before = GoldfishCardRules.Load(folder.FullName);
            File.WriteAllText(path, """
                {
                  "card": "Sphinx Summoner",
                  "note": "Searches for an artifact creature on entry.",
                  "rules": [
                    {
                      "line": "When this creature enters, you may search your library for an artifact creature card, reveal it, put it into your hand, then shuffle.",
                      "when": "enters",
                      "do": [
                        {
                          "action": "searchLibrary",
                          "find": { "types": ["artifact", "creature"] },
                          "to": "hand"
                        }
                      ]
                    }
                  ]
                }
                """);
            var active = GoldfishCardRules.Load(folder.FullName);
            File.Delete(path);
            var restored = GoldfishCardRules.Load(folder.FullName);

            Assert.NotEqual(before.Hash, active.Hash);
            Assert.Equal(before.Hash, restored.Hash);
            Play(before, includeMatch: true, enabled: false);
            Play(active, includeMatch: true, enabled: true);
            Play(active, includeMatch: false, enabled: true);
            Play(restored, includeMatch: true, enabled: false);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static void Play(GoldfishCardRules rules, bool includeMatch, bool enabled)
    {
        DeckCardEntry[] entries =
        [
            new() { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new() { Card = Card("Sphinx Summoner", "Artifact Creature — Sphinx", "Flying\n" + Line, "{3}{U}{B}", 5), Quantity = 1 },
            new() { Card = Card("Filler", "Enchantment", ""), Quantity = 6 },
            new() { Card = Card("Decoy", "Artifact", ""), Quantity = 1 },
            new() { Card = Card("Other", "Creature", ""), Quantity = 1 },
            new() { Card = Card("Hit", includeMatch ? "Artifact Creature" : "Creature", ""), Quantity = 51 },
        ];
        var decks = TableTestDecks.Create();
        decks[2] = GoldfishCardProfiler.Profile(entries, cardRules: rules);
        var summoner = decks[2].Library[0];
        Assert.Equal(enabled ? GoldfishLineStatus.Read : GoldfishLineStatus.Unread,
            Assert.Single(summoner.Lines, line => line.Text == Line).Status);
        Assert.Equal(enabled ? 1 : 0, summoner.Rules.Count);
        Assert.Null(summoner.Search);

        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var player = game.Seats[2].Player;
        player.Open();
        Assert.True(player.Cast(1, free: true));
        Assert.Contains(player.Board, permanent => permanent.Card.Name == "Sphinx Summoner");
        Assert.DoesNotContain(8, player.Hand);
        Assert.DoesNotContain(9, player.Hand);
        int found = enabled && includeMatch ? 1 : 0;
        Assert.Equal(6 + found, player.Hand.Count);
        Assert.Equal(53 - found, player.Library.Length);
    }
}
