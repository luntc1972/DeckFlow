using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishLandFetchTests
{
    private const string Marsh = "Marsh Flats";
    private const string Landscape = "Tranquil Landscape";
    private const string MarshText = "{T}, Pay 1 life, Sacrifice this land: Search your library for a Plains or Swamp card, put it onto the battlefield, then shuffle.";
    private const string LandscapeText = "{T}: Add {C}.\n{T}, Sacrifice this land: Search your library for a basic Forest, Plains, or Island card, put it onto the battlefield tapped, then shuffle.\nCycling {G}{W}{U}";
    private static GoldfishCard Fetch(string name) => Land with { Name = name, LandTypes = ManaColor.None, IsBasicLand = false, LandMana = default };

    [Theory]
    [InlineData(Marsh, ManaColor.White, false)]
    [InlineData(Marsh, ManaColor.Black, false)]
    [InlineData("Polluted Delta", ManaColor.Blue, false)]
    [InlineData("Polluted Delta", ManaColor.Black, false)]
    [InlineData("Scalding Tarn", ManaColor.Red, false)]
    [InlineData("Scalding Tarn", ManaColor.Blue, false)]
    [InlineData(Landscape, ManaColor.White, true)]
    [InlineData(Landscape, ManaColor.Green, true)]
    [InlineData(Landscape, ManaColor.Blue, true)]
    [InlineData("Evolving Wilds", ManaColor.None, true)]
    [InlineData("Terramorphic Expanse", ManaColor.None, true)]
    public void EnterLand_SparseFetch_UsesSubtypesAndBasicSupertype(string name, ManaColor type, bool basic)
    {
        var target = Land with { LandTypes = type, IsBasicLand = basic, LandMana = new Mana(ManaColor.Colorless, 1) };
        var decoy = Land with { IsBasicLand = false, LandTypes = basic ? type : ManaColor.None, LandMana = new Mana(type, 1) };
        var player = Open(GoldfishCardRules.Default, Fetch(name), target, decoy);
        Place(player, 1);

        var fetched = Assert.Single(player.Board);
        Assert.Equal(8, fetched.Id);
        Assert.Equal(basic, fetched.Tapped);
        Assert.Equal(basic ? 40d : 39d, player.Driver.Life);
        Assert.True(player.Library.Contains(9));
        Assert.Contains(1, player.Graveyard);
    }

    [Theory]
    [InlineData("Fabled Passage", false)]
    [InlineData(Marsh, true)]
    public void Cast_SoloEntryFinishesAllPlacementsBeforePayingForFetch(string name, bool payLife)
    {
        var station = Spell("Station", 0) with
        {
            IsPermanent = true,
            Effects = [new Effect(EffectKind.ExilePermanents, Trigger.Resolution, 4)],
            EffectLineIndexes = [0],
            EntryTriggerLines = [0],
        };
        var deck = Deck([Blank], [station, Blank, Blank, Blank, Blank, Blank, Blank, Fetch(name), Land, Land, Land, Land]);
        var game = new GoldfishGame(deck, null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, useStack: true);
        var player = game.Player!;
        player.Open();

        Assert.True(player.Cast(1));

        Assert.Equal([9, 10, 11, 12], player.Board.Where(piece => piece.Land).Select(piece => piece.Id));
        Assert.False(player.Board.Single(piece => piece.Id == 12).Tapped);
        Assert.Equal(payLife ? 39 : 40, game.Life);
        Assert.Equal(1, player.SpellsCastThisTurn);
        Assert.Null(game.StackStopReason);
    }

    [Fact]
    public void Cast_SoloLandfallDrawsOnlyTargetBeforeFetchActivation()
    {
        var station = Spell("Station", 0) with
        {
            IsPermanent = true,
            Effects =
            [
                new Effect(EffectKind.ExilePermanents, Trigger.Resolution, 1),
                new Effect(EffectKind.Draw, Trigger.Landfall, 1),
            ],
            EffectLineIndexes = [0, 1],
            EntryTriggerLines = [0],
        };
        var deck = Deck([Blank], [station, Blank, Blank, Blank, Blank, Blank, Blank, Fetch(Marsh), Land]);
        var game = new GoldfishGame(deck, null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, useStack: true);
        var player = game.Player!;
        player.Open();

        Assert.True(player.Cast(1));

        Assert.Contains(9, player.Hand);
        Assert.False(Assert.Single(player.Board, piece => piece.Id == 8).Tapped);
        Assert.Equal(40, game.Life);
        Assert.Null(game.StackStopReason);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlayLand_PaidFetch_OpensPriorityAfterCostsAndRechecksTheLibrary(bool removeTarget)
    {
        var deck = Deck([Blank], [Fetch(Marsh), Blank, Blank, Blank, Blank, Blank, Blank, Land]);
        var archivist = Assert.Single(Profile(Card("Archivist of Oghma", "Creature — Halfling Cleric",
            "Flash\nWhenever an opponent searches their library, you gain 1 life and draw a card.", "{1}{W}", 2)).Library,
            c => c.Name == "Archivist of Oghma");
        bool sawPriority = false;
        GoldfishPlayer? paying = null;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (paying is not null && !sawPriority)
                {
                    sawPriority = true;
                    Assert.Equal(39d, paying.Driver.Life);
                    Assert.Contains(1, paying.Graveyard);
                    Assert.Empty(paying.Board);
                    Assert.Equal(8, paying.TopCard);
                    if (removeTarget)
                    {
                        paying.MillFromTop(1);
                    }
                }
            },
        };
        var game = new TableGame([deck, Deck([Blank], [archivist]), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var rival = game.Seats[1].Player;
            Assert.True(rival.Hand.Remove(1));
            rival.Resolve(1);
            paying = seat.Player;
            Assert.True(paying.Policy.PlayLand());
            Assert.True(sawPriority);
            Assert.Equal(39d, paying.Driver.Life);
            Assert.Equal(removeTarget, paying.Board.Count == 0);
            if (!removeTarget)
            {
                Assert.Equal(8, Assert.Single(paying.Board).Id);
            }
            Assert.Equal(41d, rival.Driver.Life);
            Assert.Equal(7, rival.Hand.Count);
            paying = null;
        });
        Assert.True(sawPriority);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 40)]
    public void EnterLand_UnusableMarshFlats_DoesNotTapForInferredMana(bool disabled, int life)
    {
        var rules = disabled ? LocalRules("""{"card":"Marsh Flats","enabled":false}""") : GoldfishCardRules.Default;
        var source = Printed(Marsh, MarshText, rules);
        var player = Open(rules, source, Land);
        ((GoldfishGame)player.Driver).Life = life;
        Place(player, 1);
        Assert.Equal(1, Assert.Single(player.Board).Id);
        Assert.Equal(0, player.Mana.Available);
        Assert.Equal((double)life, player.Driver.Life);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EnterLand_LandscapeWithNoLegalTarget_RetainsOnlyPrintedColorlessMana(bool disabled)
    {
        var rules = disabled ? LocalRules("""{"card":"Tranquil Landscape","enabled":false}""") : GoldfishCardRules.Default;
        var player = Open(rules, Printed(Landscape, LandscapeText, rules), Land with { LandTypes = ManaColor.Red });
        Place(player, 1);
        Assert.Equal(1, Assert.Single(player.Board).Id);
        Assert.False(player.Mana.Pay(new Cost { Symbols = [new Symbol(ManaColor.White)] }));
        Assert.True(player.Mana.Pay(new Cost { Symbols = [new Symbol(ManaColor.Colorless)] }));
    }

    [Fact]
    public void EnterLand_LocalFetch_PaysLifeAndHonorsConditionalEntry()
    {
        var rules = LocalRules("""
            { "card":"Local Expedition", "note":"Find a Mountain.",
              "landFetch":{ "basicOnly":false, "types":["Mountain"], "payLife":2, "entersTapped":false } }
            """);
        var player = Open(rules, Fetch("Local Expedition"),
            Land with { IsBasicLand = false, LandTypes = ManaColor.Red, EntersUntapped = false });
        Place(player, 1);
        var fetched = Assert.Single(player.Board);
        Assert.Equal(8, fetched.Id);
        Assert.True(fetched.Tapped);
        Assert.Equal(38d, player.Driver.Life);
    }

    [Fact]
    public void EnterLand_FabledPassage_FourthLandEntersTappedBeforeUntapping()
    {
        var rules = LocalRules("""
            { "card":"Test Plains", "note":"Gain life only on untapped entry.",
              "landTrigger":{ "when":"entersUntapped", "action":"gainLife", "count":2 } }
            """);
        var player = Open(rules, Fetch("Fabled Passage"), Land with { Name = "Test Plains" });
        for (int id = 2; id <= 4; id++)
        {
            Place(player, id);
        }
        Place(player, 1);
        Assert.False(Assert.Single(player.Board, p => p.Id == 8).Tapped);
        Assert.Equal(40d, player.Driver.Life);
    }

    [Theory]
    [InlineData("""{"basicOnly":false,"entersTapped":true}""")]
    [InlineData("""{"basicOnly":true,"entersTapped":false,"untapAtLands":4}""")]
    [InlineData("""{"basicOnly":true,"entersTapped":true,"payLife":0}""")]
    [InlineData("""{"basicOnly":true,"entersTapped":true,"types":["Wastes"]}""")]
    [InlineData("""{"basicOnly":true,"entersTapped":true,"types":["Island","Island"]}""")]
    [InlineData("""{"basicOnly":true,"entersTapped":true,"unknown":1}""")]
    public void Load_InvalidFetch_RejectsRule(string fetch)
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            { "card":"Local Expedition", "note":"Invalid fetch.", "landFetch":{{fetch}} }
            """));
        Assert.Contains("landFetch", error.Message);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ActivateFetchLand_PlayedOrSearchedLand_ResolvesLandfallBeforeActivation(bool stack, bool searched)
    {
        var observer = TableTestDecks.Creature("Observer", 1, new Effect(EffectKind.LifeGain, Trigger.Landfall, 1));
        var land = Fetch(Marsh) with { LandTypes = ManaColor.Red };
        var search = Spell("Land search", 0) with
        {
            Types = CardType.Sorcery,
            LandsToBattlefield = 1,
            SearchedLandTypes = ManaColor.Red,
        };
        var deck = Deck([Blank], [searched ? search : land, observer, Blank, Blank, Blank, Blank, Blank,
            searched ? land : Blank, Land]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        bool checkedEntry = false;
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            seat.Life = 1;
            Assert.True(player.Hand.Remove(2));
            player.Resolve(2);
            if (searched)
            {
                Assert.True(player.Cast(1, free: true));
                if (pilot is not null)
                {
                    // The initial spell has resolved. The next main-phase decision can activate the land.
                    Assert.Contains(player.Board, p => p.Card.Name == Marsh);
                    pilot.FinishModelAction();
                }
            }
            else
            {
                Assert.True(player.Policy.PlayLand());
            }

            // The first landfall makes paying one life safe. The fetched land triggers a second gain.
            Assert.Equal(2d, seat.Life);
            Assert.Contains(searched ? 8 : 1, player.Graveyard);
            Assert.Equal(9, Assert.Single(player.Board, p => p.Land).Id);
            checkedEntry = true;
        });
        Assert.True(checkedEntry);
    }

    [Fact]
    public void PlayLand_StackActionRejected_LeavesUnpaidSourceInPlay()
    {
        var spell = Spell("Setup", 0) with { Types = CardType.Instant };
        var deck = Deck([Blank], [Fetch(Marsh), spell, Blank, Blank, Blank, Blank, Blank, Land]);
        var pilot = new GoldfishStackPilot { UseCardModels = true, ActionLimit = 1 };
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            Assert.True(seat.Player.Cast(2, free: true));
            Assert.True(seat.Player.Policy.PlayLand());
            Assert.Equal(StackExit.Stopped, pilot.Exit);
            Assert.False(Assert.Single(seat.Player.Board).Tapped);
            Assert.Equal(40d, seat.Life);
            Assert.DoesNotContain(1, seat.Player.Graveyard);
        });
        Assert.Equal("Action limit", pilot.StopReason);
    }

    [Fact]
    public void EnterLand_ExactBasicFetchTemplate_SupportsUnknownNamesAndExplicitDisable()
    {
        const string text = "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle.";
        const string name = "Local Fork";
        var rules = GoldfishCardRules.Default;
        var player = Open(rules, Printed(name, text, rules), Land);
        Place(player, 1);
        var target = Assert.Single(player.Board);
        Assert.Equal(8, target.Id);
        Assert.True(target.Tapped);

        rules = LocalRules("""{"card":"Local Fork","enabled":false}""");
        player = Open(rules, Printed(name, text, rules), Land);
        Place(player, 1);
        Assert.Equal(1, Assert.Single(player.Board).Id);
        Assert.Equal(0, player.Mana.Available);
    }

    [Fact]
    public void ActivateLandModels_InitiallyTappedFetch_ActivatesOnlyAfterUntap()
    {
        var player = Open(GoldfishCardRules.Default, Fetch(Marsh), Land);
        Assert.True(player.Hand.Remove(1));
        player.EnterLand(1, forceTapped: true);
        player.ActivateLandModels();
        Assert.Equal(1, Assert.Single(player.Board).Id);
        player.Board[0].Tapped = false;
        player.ActivateLandModels();
        Assert.Equal(8, Assert.Single(player.Board).Id);
        Assert.Equal(39d, player.Driver.Life);
    }

    [Fact]
    public void Load_OverrideDropsFetch_RejectsPartialReplacement()
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules("""
            { "card":"Marsh Flats", "note":"Omit fetch.",
              "landEntry":{ "condition":"minimumLands", "count":1 } }
            """));
        Assert.Contains("landFetch", error.Message);
    }

    [Fact]
    public void EnterLand_SuccessfulActivation_ShufflesRemainingLibrary()
    {
        var deck = Deck([Blank], [Fetch(Marsh), Land]);
        var script = new GoldfishScript { KeepOpeningHand = true };
        var player = new GoldfishGame(deck, null, 5, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        if (!player.Hand.Remove(1))
        {
            player.SetAside(player.Library.IndexOf(1));
        }
        if (player.Hand.Remove(2))
        {
            player.PutOnTop(2);
        }
        var before = player.Library.ToArray().Where(id => id != 2).ToArray();

        player.EnterLand(1);

        Assert.Equal(2, Assert.Single(player.Board).Id);
        Assert.False(player.Library.SequenceEqual(before));
        Assert.Equal(before.Order(), player.Library.ToArray().Order());
    }

    [Fact]
    public void Describe_BasicFetchUnderAnotherName_ReportsSharedRuleUnlessDisabled()
    {
        const string text = "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle.";
        var rules = GoldfishCardRules.Default;
        var fetch = Printed("Second Expedition", text, rules);
        var deck = Deck([Blank], [fetch]);
        Assert.Contains(rules.Describe(deck), row => row.Contains("Second Expedition") && row.Contains("basic-fetch.json"));
        Assert.DoesNotContain(rules.Describe(Deck([Blank], [fetch with { OracleText = text + " Scry 1." }])),
            row => row.Contains("basic-fetch.json"));
        var disabled = LocalRules("""{"card":"Second Expedition","enabled":false}""");
        Assert.DoesNotContain(disabled.Describe(deck), row => row.Contains("basic-fetch.json"));
        Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"landText":"{{text}}","note":"Not a named rule.","landFetch":{"basicOnly":true,"entersTapped":false} }
            """));
    }

    [Fact]
    public void Cast_TwoLandsEnterFromSearch_WaitsForBothBeforeActivatingFetch()
    {
        var search = Spell("Find two Mountains", 0) with
        {
            Types = CardType.Sorcery,
            LandsToBattlefield = 2,
            SearchedLandTypes = ManaColor.Red,
        };
        var passage = Fetch("Fabled Passage") with { LandTypes = ManaColor.Red, LandMana = new Mana(ManaColor.Red, 1) };
        var other = Fetch("Other Mountain") with { LandTypes = ManaColor.Red };
        var player = Open(GoldfishCardRules.Default, search, passage, other, Land);
        Place(player, 2);
        Place(player, 3);

        Assert.True(player.Cast(1, free: true));

        Assert.Equal(4, player.Board.Count);
        Assert.Contains(8, player.Graveyard);
        Assert.False(Assert.Single(player.Board, p => p.Id == 10).Tapped);
    }

    [Fact]
    public void Attach_RestrictedScriptedPilot_RejectsSparseFetchDisguisedAsBlueBasic()
    {
        var fake = Land with { Name = "Evolving Wilds", LandTypes = ManaColor.Blue, LandMana = new Mana(ManaColor.Blue, 1) };
        var deck = Deck([Blank], [fake]);
        var error = Assert.Throws<NotSupportedException>(() =>
            new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
                new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: new GoldfishStackPilot()));
        Assert.Contains(fake.Name, error.Message);
    }

    [Fact]
    public void FinishModelAction_OpponentsFetch_WaitsForOwnersMainPhase()
    {
        var deck = Deck([Blank], [Fetch(Marsh), Blank, Blank, Blank, Blank, Blank, Blank, Land]);
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        var game = new TableGame([Deck([Blank], []), deck, Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        var owner = game.Seats[1].Player;
        bool activated = false;
        game.Run(default, _ =>
        {
            if (game.Turn == 1)
            {
                Place(owner, 1);
                pilot.FinishModelAction();
                Assert.Equal(1, Assert.Single(owner.Board).Id);
                Assert.Equal(40d, owner.Driver.Life);
            }
            if (game.Turn == 2)
            {
                pilot.FinishModelAction();
                Assert.Equal(8, Assert.Single(owner.Board).Id);
                Assert.Equal(39d, owner.Driver.Life);
                activated = true;
            }
        });
        Assert.True(activated);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResolveFetch_MysticSanctuary_PutsInstantOnTopAfterShuffle(bool stack)
    {
        var island = Land with { Name = "Island", LandTypes = ManaColor.Blue };
        var sanctuary = island with { Name = "Mystic Sanctuary", IsBasicLand = false };
        var instant = Spell("Recovered", 1) with { Types = CardType.Instant };
        var deck = Deck([Blank], [Fetch("Polluted Delta"), island, island, island, instant, sanctuary]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true }, stackPilot: pilot);
        bool checkedTop = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            for (int i = 1; i <= 6; i++)
            {
                if (!player.Hand.Remove(i))
                {
                    player.SetAside(player.Library.IndexOf(i));
                }
            }
            player.PutOnTop(6);
            player.RecordGraveyardCard(5);
            player.EnterLand(2);
            player.EnterLand(3);
            player.EnterLand(4);
            player.EnterLand(1);
            pilot?.FinishModelAction();

            Assert.False(Assert.Single(player.Board, land => land.Id == 6).Tapped);
            Assert.DoesNotContain(5, player.Graveyard);
            Assert.Equal(5, player.TopCard);
            checkedTop = true;
        });
        Assert.True(checkedTop);
    }

    [Fact]
    public void ResolveFetch_Surveil_SeesTheShuffledTopCard()
    {
        var control = FetchSwamp("Swamp");
        var surveil = FetchSwamp("Shadowy Backstreet");
        Assert.Contains(control.TopCard, surveil.Graveyard);
        Assert.True(control.Library[..^1].SequenceEqual(surveil.Library));

        static GoldfishPlayer FetchSwamp(string name)
        {
            var target = Land with { Name = name, LandTypes = ManaColor.Black };
            var deck = Deck([Blank], [Fetch(Marsh), target]);
            var player = new GoldfishGame(deck, null, 5, 0, new GoldfishStatistics(), new GoldfishScript { KeepOpeningHand = true }).Player!;
            player.Open();
            for (int i = 1; i <= 2; i++)
            {
                if (!player.Hand.Remove(i))
                {
                    player.SetAside(player.Library.IndexOf(i));
                }
            }
            player.PutOnTop(2);
            player.EnterLand(1);
            return player;
        }
    }

    private static GoldfishCard Printed(string name, string text, GoldfishCardRules rules)
    {
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = Card(name, "Land", text), Quantity = 1 },
            new DeckCardEntry { Card = Card("Plains", "Basic Land — Plains", "{T}: Add {W}.") with { ProducedMana = ["W"] }, Quantity = 59 },
        ], cardRules: rules);
        return Assert.Single(deck.Library, c => c.Name == name);
    }

    private static GoldfishPlayer Open(GoldfishCardRules rules, GoldfishCard fetch, params GoldfishCard[] targets)
    {
        var deck = Deck([Blank], [fetch, Land, Land, Land, Blank, Blank, Blank, .. targets]) with { CardRules = rules };
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        return player;
    }

    private static void Place(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        player.EnterLand(id);
    }
}
