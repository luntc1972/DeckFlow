using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Board-only repeatable untap finishes with live mana, readiness, and interaction.</summary>
public sealed class TableRepeatableUntapFinishTests
{
    /// <summary>The finish uses current board state and remains opt-in.</summary>
    [Theory]
    [InlineData("legal", true)]
    [InlineData("disabled", false)]
    [InlineData("not enough mana", false)]
    [InlineData("one land", false)]
    [InlineData("restricted land", false)]
    [InlineData("tapped land", false)]
    [InlineData("new Elder", false)]
    [InlineData("new Sharpshooter", false)]
    [InlineData("missing Staff", false)]
    [InlineData("unknown equipment", false)]
    [InlineData("shroud", false)]
    [InlineData("damage prevention", false)]
    [InlineData("Seal of Primordium", false)]
    [InlineData("Walking Ballista", false)]
    [InlineData("Blood Moon", false)]
    [InlineData("Living Plane", false)]
    [InlineData("Vedalken Orrery", false)]
    [InlineData("opposing mana ability", true)]
    [InlineData("nonactive pilot", false)]
    public void Run_RepeatableUntapFinish_RequiresLegalBoard(string scenario, bool wins)
    {
        TableGame game = Game(enabled: scenario != "disabled");
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            var pilot = scenario == "nonactive pilot" ? game.Seats[1] : active;
            SetBoard(pilot, game.Turn, scenario);
            string? opposingText = scenario switch
            {
                "damage prevention" => "Prevent all damage that would be dealt to you.",
                "Seal of Primordium" => "Sacrifice this enchantment: Destroy target artifact or enchantment.",
                "Walking Ballista" => "Remove a +1/+1 counter from this creature: It deals 1 damage to any target.",
                "Blood Moon" => "Nonbasic lands are Mountains.",
                "Living Plane" => "All lands are 1/1 creatures that are still lands.",
                "Vedalken Orrery" => "You may cast spells as though they had flash.",
                "opposing mana ability" => "{T}: Add {G}.",
                _ => null,
            };
            if (opposingText is not null)
            {
                Add(game.Seats[1], new GoldfishCard { Name = scenario, IsPermanent = true, OracleText = opposingText }, id: 81);
            }

            pilot.Player.Policy.CheckBoardCombo();
            Assert.Equal(wins, game.WonByRepeatableUntapFinish);
            if (!wins)
            {
                pilot.Player.Board.Clear();
            }
        });

        Assert.Equal(wins, game.Winner is not null);
        if (wins)
        {
            Assert.Equal(TableLossCause.Combo, game.WinCause);
        }
    }

    [Fact]
    public void Run_ThreatDiscoveryWithRepeatableUntapEnabled_RecordsComboWins()
    {
        var elder = Creature("Argothian Elder", "{T}: Untap two target lands.") with { IsModelled = true };
        var shooter = Creature("Goblin Sharpshooter", "{T}: This creature deals 1 damage to any target.") with { IsModelled = true };
        var staff = Spell("Staff of Domination", 3) with
        {
            IsPermanent = true,
            Types = CardType.Artifact,
            Effects = [new Effect(EffectKind.LifeGain, Trigger.Resolution, 1)],
            OracleText = "{1}: Untap this artifact.\n{3}, {T}: Untap target creature.",
        };
        var land = Land with
        {
            Name = "Fixture mana land",
            IsBasicLand = false,
            LandMana = new Mana(ManaColor.Green, 3),
            OracleText = "{T}: Add {G}{G}{G}.",
        };
        var decks = TableTestDecks.Create();
        decks[0] = Deck([elder, shooter], [.. Enumerable.Repeat(land, 40), .. Enumerable.Repeat(staff, 20)]);
        var options = new TableOptions { Games = 100, Seed = 7, Threats = true, EnableRepeatableUntapFinish = true };
        var settings = new TableThreatSettings(DiscoveryGames: options.Games, DiscoveryFirstGame: 0,
            ConfirmationPairs: 1, ConfirmationRange: 1, Workers: 1);

        var report = TableSimulator.Run(decks, options, settings, default);

        Assert.True(report.Seats[0].ComboWins > 0);
        Assert.Equal(report.Seats[0].WinRate, report.Threats![0].StepOneWinRate);
    }

    /// <summary>Supported removal can resolve, and unresolved answers to activated abilities make the finish unsafe.</summary>
    [Theory]
    [InlineData("Instant", "Destroy target land.", true)]
    [InlineData("Instant", "Counter target activated or triggered ability.", false)]
    [InlineData("Land", "Channel — {1}{U}, Discard this card: Return target artifact to its owner's hand.", false)]
    public void Run_RepeatableUntapFinish_OpposingAnswerStopsWin(string type, string oracle, bool answersThroughRemovalWindow)
    {
        var answer = Profile(Card("Opponent answer", type, oracle, "{1}", 1))
            .Library.Single(card => card.Name == "Opponent answer");
        TableGame game = Game(enabled: true, removal: answer);
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }

            SetBoard(active, game.Turn, "legal");
            var opponent = game.Seats[1];
            opponent.Player.Hand.Clear();
            opponent.Player.Hand.Add(1);
            opponent.Player.EnterLand(2, false);

            active.Player.Policy.CastNext();

            Assert.False(game.WonByRepeatableUntapFinish);
            Assert.Equal(answersThroughRemovalWindow ? 1 : 0, active.CombosStopped);
            Assert.Equal(answersThroughRemovalWindow, opponent.Player.Hand.Count == 0);
            Assert.Equal(!answersThroughRemovalWindow,
                active.Player.Board.Any(permanent => permanent.Card.Name == "Gaea's Cradle"));
            active.Player.Board.Clear();
        });

        Assert.Null(game.Winner);
    }

    /// <summary>Creates a deterministic table with a deck containing the proposed repeatable finish.</summary>
    private static TableGame Game(bool enabled, GoldfishCard? removal = null)
    {
        GoldfishDeck[] decks = TableTestDecks.Create();
        if (removal is not null)
        {
            decks[1] = Deck([Blank], [removal, Land]);
        }

        return new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true },
            enableRepeatableUntapFinish: enabled);
    }

    /// <summary>Installs the fixture pieces, lands, and answers for the finish attempt.</summary>
    private static void SetBoard(TableGame.Seat seat, int turn, string scenario)
    {
        Add(seat, Creature("Argothian Elder", "{T}: Untap two target lands."), 20, scenario == "new Elder" ? turn : 0);
        Add(seat, Creature("Goblin Sharpshooter", "{T}: This creature deals 1 damage to any target."), 21,
            scenario == "new Sharpshooter" ? turn : 0);
        Add(seat, Creature("Creature token", ""), 22);
        if (scenario != "not enough mana")
        {
            Add(seat, Creature("Creature token", ""), 23);
        }

        if (scenario != "missing Staff")
        {
            Add(seat, new GoldfishCard
            {
                Name = "Staff of Domination",
                IsPermanent = true,
                Types = CardType.Artifact,
                OracleText = "{1}: Untap this artifact.\n{3}, {T}: Untap target creature.",
            }, 24);
        }

        Add(seat, new GoldfishCard
        {
            Name = "Gaea's Cradle",
            IsLand = true,
            OracleText = "{T}: Add {G} for each creature you control.",
        }, 25);
        if (scenario != "one land")
        {
            var land = new GoldfishCard
            {
                Name = "Forest",
                IsLand = true,
                IsBasicLand = true,
                LandMana = new Mana(ManaColor.Green, 1),
            };
            if (scenario == "restricted land")
            {
                land = land with
                {
                    Name = "Restricted land",
                    IsBasicLand = false,
                    OracleText = "{T}: Add {G}. Spend this mana only to cast creature spells.",
                };
            }

            Add(seat, land, 26, scenario == "Living Plane" ? turn : 0).Tapped = scenario == "tapped land";
        }

        if (scenario is "unknown equipment" or "shroud")
        {
            Add(seat, new GoldfishCard
            {
                Name = "Unknown permanent",
                IsPermanent = true,
                Types = scenario == "unknown equipment" ? CardType.Equipment : CardType.Enchantment,
                OracleText = scenario == "shroud" ? "Creatures you control have shroud." : "",
            }, 27);
        }
    }

    /// <summary>Builds a creature with the required untap-loop role and printed ability.</summary>
    private static GoldfishCard Creature(string name, string oracleText) => new()
    {
        Name = name,
        IsPermanent = true,
        IsCreature = true,
        Types = CardType.Creature,
        OracleText = oracleText,
        Toughness = 1,
    };

    /// <summary>Places a fixture piece on the table with its specified permanent state.</summary>
    private static Permanent Add(TableGame.Seat seat, GoldfishCard card, int id, int turn = 0)
    {
        var permanent = new Permanent(card, id, turn, card.IsLand, false, card.IsCreature ? 1 : 0);
        seat.Player.Board.Add(permanent);
        return permanent;
    }
}
