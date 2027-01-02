using System.Runtime.CompilerServices;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Both schedulers consume the same external, author-supplied rule.</summary>
public sealed class GoldfishLocalAuthorTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Cast_LocalEntrySearch_FindsOnlyGoblinWhenEnabled(bool stack, bool enabled)
    {
        var rules = enabled ? GoldfishCardRules.Load(Folder()) : GoldfishCardRules.Default;
        var matron = Card("Goblin Matron", "Creature — Goblin",
            "When this creature enters, you may search your library for a Goblin card, reveal that card, put it into your hand, then shuffle.",
            "{2}{R}", 3);
        var (_, library) = GoldfishCardProfiler.ProfileCards([
            new DeckCardEntry { Card = matron, Quantity = 1 },
            new DeckCardEntry { Card = Card("Llanowar Elves", "Creature — Elf Druid", "{T}: Add {G}.", "{G}", 1), Quantity = 1 },
            new DeckCardEntry { Card = Card("Raging Goblin", "Creature — Goblin Berserker", "Haste", "{R}", 1), Quantity = 1 }
        ], rules);
        Assert.Equal(enabled ? 1 : 0, library[0].Rules.Count);
        var deck = Deck([Blank], [library[0], .. Enumerable.Repeat(Blank, 7), library[1], library[2]]) with { CardRules = rules };
        var other = Deck([Blank], []);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame([deck, other, other, other], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var p = seat.Player;
            int hand = p.Hand.Count;
            Assert.True(p.Cast(1, free: true));
            Assert.Equal(enabled ? hand : hand - 1, p.Hand.Count);
            Assert.Equal(enabled, p.Hand.Contains(10));
            Assert.DoesNotContain(9, p.Hand);
            ran = true;
        });
        Assert.True(ran);
    }

    private static string Folder([CallerFilePath] string file = "") =>
        Path.Combine(Path.GetDirectoryName(file)!, "Fixtures", "LocalAuthor");
}
