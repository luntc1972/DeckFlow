using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed partial class GoldfishLandSagaTests
{
    [Fact]
    public void Search_ChoosesALandWithANewColor_ConsidersExpectedChapterMana()
    {
        var existing = Land with { Name = "Another Plains", IsBasicLand = false };
        var player = Open(GoldfishCardRules.Default, Land, Blank, Blank, Blank, Blank, Blank, Blank,
            existing, Sparse with { IsBasicLand = false });
        Place(player, 1);
        player.Policy.Search.Resolve(Blank with { LandsToHand = 1 });
        Assert.Contains(9, player.Hand);
        Assert.DoesNotContain(8, player.Hand);
        Assert.Equal(1, player.Mana.Available);
    }

    [Fact]
    public void Search_ChoosesTwoLands_CountsExpectedChapterColorOnlyOnce()
    {
        var colorless = Sparse with { Name = "Vault", IsBasicLand = false };
        var green = Land with { Name = "Wood", IsBasicLand = false, LandMana = new Mana(ManaColor.Green, 1) };
        var player = Open(GoldfishCardRules.Default, Blank, Blank, Blank, Blank, Blank, Blank, Blank,
            Sparse with { IsBasicLand = false }, colorless, green);
        player.Policy.Search.Resolve(Blank with { LandsToHand = 2 });
        Assert.Contains(8, player.Hand);
        Assert.Contains(10, player.Hand);
        Assert.DoesNotContain(9, player.Hand);
        Assert.Equal(0, player.Mana.Available);
    }

    [Fact]
    public void ResolveChapter_LegacyLandSearch_SeesColorsAfterSacrificeAndRunsOnce()
    {
        const string text = "When this artifact enters, search your library for a land card, put it onto the battlefield, then shuffle.";
        var artifact = Profile(GoldfishCardProfilerTests.Card("Survey Lens", "Artifact", text, "{1}", 1), GoldfishCardRules.Default);
        Assert.Equal(1, artifact.LandsToBattlefield);
        var colorless = Sparse with { Name = "Dunes", IsBasicLand = false };
        var green = Land with { Name = "Wood", IsBasicLand = false, LandMana = new Mana(ManaColor.Green, 1) };
        var player = Open(GoldfishCardRules.Default, Sparse, Blank, Blank, Blank, Blank, Blank, Blank, artifact, colorless, green);
        Place(player, 1);
        player.Proliferate();
        player.Proliferate();

        // While the Saga still contributes colorless, green would win. After sacrifice the first land wins the tie.
        Assert.Contains(1, player.Graveyard);
        Assert.Equal(9, Assert.Single(player.Board, piece => piece.Land).Id);
        Assert.Contains(10, player.Library.ToArray());
    }

    [Fact]
    public void ResolveChapter_ArtifactSearchTrigger_WaitsForSacrificeAndSurvivesSourceRemoval()
    {
        const string text = "When this artifact enters, search your library for a basic land card, reveal it, put it into your hand, then shuffle.";
        var artifact = Profile(GoldfishCardProfilerTests.Card("Survey Lens", "Artifact", text, "{1}", 1), GoldfishCardRules.Default);
        Assert.NotNull(artifact.Search);
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Sparse, Blank, Blank, Blank, Blank, Blank, Blank, artifact, Land]);
        GoldfishPlayer? pending = null;
        bool responded = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (pending is null || responded || pending.Board.Find(p => p.Id == 8) is not { } source)
                {
                    return;
                }
                responded = true;
                Assert.Contains(1, pending.Graveyard);
                Assert.DoesNotContain(9, pending.Hand);
                pending.Remove(source);
            },
        };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Place(player, 1);
            pilot.FinishModelAction();
            player.Proliferate();
            pilot.FinishModelAction();
            player.Proliferate();
            pending = player;
            pilot.FinishModelAction();
            pending = null;
            Assert.True(responded);
            Assert.Contains(9, player.Hand);
            Assert.Contains(8, player.Graveyard);
        });
    }

    [Fact]
    public void ResolveChapter_SearchedArtifactEntry_ReceivesPriorityAfterSacrificeBeforeDraw()
    {
        var decks = TableTestDecks.Create();
        var artifact = Artifact("{0}") with { Effects = [new Effect(EffectKind.Draw, Trigger.Resolution, 1)] };
        decks[0] = Deck([Blank], [Sparse, Blank, Blank, Blank, Blank, Blank, Blank, artifact, Blank]);
        GoldfishPlayer? pending = null;
        bool seen = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (pending is null || seen || !pending.Board.Exists(p => p.Id == 8))
                {
                    return;
                }
                seen = true;
                Assert.Contains(1, pending.Graveyard);
                Assert.DoesNotContain(9, pending.Hand);
            },
        };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Place(player, 1);
            pilot.FinishModelAction();
            player.Proliferate();
            pilot.FinishModelAction();
            player.Proliferate();
            pending = player;
            pilot.FinishModelAction();
            pending = null;
            Assert.Contains(9, player.Hand);
        });
        Assert.True(seen);
    }

    [Fact]
    public void ResolveChapter_SourceRemovedAfterPayment_ConstructResolvesAndSearchReadsChangedLibrary()
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Sparse, Land, Land, Artifact("{0}"), Blank, Blank, Blank, Artifact("{1}")]);
        GoldfishPlayer? pending = null;
        bool removed = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (removed || pending is null || !pending.Board[0].Tapped)
                {
                    return;
                }
                removed = true;
                Assert.Equal(0, Tokens(pending));
                Assert.Equal(0, pending.Mana.Available);
                pending.Remove(pending.Board[0]);
                pending.Draw(1);
                Assert.Contains(8, pending.Hand);
                Assert.True(pending.Hand.Remove(4));
                pending.PutOnTop(4);
            },
        };
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], Script, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Place(player, 1);
            Place(player, 2);
            Place(player, 3);
            pilot.FinishModelAction();
            player.Proliferate();
            pilot.FinishModelAction();
            player.Proliferate();
            pending = player;
            pilot.FinishModelAction();
            pending = null;

            Assert.Contains(8, player.Hand);
            Assert.Contains(player.Board, p => p.Id == 4);
            Assert.Equal(1, Tokens(player));
            Assert.Single(player.Graveyard, id => id == 1);
        });
        Assert.True(removed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Completed_CounteredOrIllegalChapter_WaitsForEveryChapterAndDoesNotGrantOrSearch(int mode)
    {
        var player = Open(GoldfishCardRules.Default, Sparse, Blank, Blank, Blank, Blank, Blank, Blank, Artifact("{0}"));
        Place(player, 1);
        var source = Assert.Single(player.Board);
        var state = Assert.IsType<GoldfishPlayer.SagaState>(source.Saga);
        IGoldfishStackHost<GoldfishStackPilot.Item> host = new GoldfishStackPilot { UseCardModels = true };

        // Chapter countermagic is not a pilot card yet. Drive its completion boundary directly.
        state.Lore = 3;
        state.Pending = 2;
        var second = new GoldfishStackPilot.Item(1, Source: source, Chapter: state.Rules.Chapters[1]);
        var final = new GoldfishStackPilot.Item(1, Source: source, Chapter: state.Rules.Chapters[2]);
        host.Completed(new(2, 0, final, 0), mode == 0 ? StackOutcome.Countered : StackOutcome.AllTargetsIllegal);
        Assert.False(player.SacrificeCompletedSagas());
        Assert.Equal(1, state.Pending);
        Assert.Same(source, Assert.Single(player.Board));
        host.Completed(new(1, 0, second, 0), StackOutcome.Countered);
        Assert.Equal(0, state.Pending);
        Assert.Null(state.GrantedActivation);
        Assert.True(player.SacrificeCompletedSagas());
        Assert.Empty(player.Board);
        Assert.Contains(1, player.Graveyard);
        Assert.Contains(8, player.Library.ToArray());
    }

    [Fact]
    public void ResolveChapter_CounteredManaGrant_LaterActivationStillWorksAndDoesNotAddMana()
    {
        var player = Open(GoldfishCardRules.Default, Sparse, Land, Land);
        Place(player, 1);
        var source = player.Board[0];
        var state = source.Saga!;
        state.GrantedMana = default;
        Assert.Equal(0, player.Mana.Available);
        Place(player, 2);
        Place(player, 3);
        player.Proliferate();
        Assert.Equal(2, player.Mana.Available);
        Assert.NotNull(state.GrantedActivation);
        player.ActivateLandModels();
        Assert.Equal(1, Tokens(player));
        Assert.True(source.Tapped);
    }

    [Fact]
    public void Profile_IndependentPrintedMana_SurvivesDisabledChapterGrant()
    {
        var disabled = LocalRules($$"""{"card":"{{Name}}","enabled":false}""");
        var card = Read(Name, "{T}: Add {G}.\n" + Text, disabled);
        Assert.Equal(ManaColor.Green, card.LandMana.Colors);
        Assert.Equal(1, card.LandMana.Amount);
    }

    [Theory]
    [InlineData("activation")]
    [InlineData("missing")]
    [InlineData("additional")]
    [InlineData("symbol")]
    [InlineData("mana")]
    public void Load_PrintedChapterConflictsWithConfiguredMana_RejectsRule(string mismatch)
    {
        string chapter = mismatch switch
        {
            "activation" => $$"""
                {"number":1,"line":{{System.Text.Json.JsonSerializer.Serialize(Second[1..])}},
                 "action":"grantLandActivation","cost":"{1}","tap":true,"kind":"construct"}
                """,
            "mana" => """
                {"number":1,"line":"I — This Saga gains \"{T}: Add {G}.\"","action":"grantTapMana","colors":["colorless"],"amount":1}
                """,
            _ => $$"""
                {"number":1,"line":"I — Search your library for an artifact card with mana cost {{(mismatch == "additional" ? "{0}" : mismatch == "symbol" ? "{W}" : "{0} or {1}")}}, put it onto the battlefield, then shuffle.",
                 "action":"searchToBattlefield","type":"artifact","printedCosts":{{(mismatch == "additional" ? "[\"{0}\",\"{1}\"]" : "[\"{0}\"]")}},"shuffle":true}
                """,
        };
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Conflicting Story","note":"Invalid chapter.","saga":{"chapters":[{{chapter}}]} }
            """));
        Assert.Contains("saga.chapters", error.Message);
    }

    [Theory]
    [InlineData("0", "I", "true")]
    [InlineData("2", "II", "true")]
    [InlineData("1", "II", "true")]
    [InlineData("1", "I", "false")]
    public void Load_InvalidChapterOrderOrTap_RejectsRule(string number, string numeral, string tap)
    {
        var error = Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Bad Story","note":"Invalid chapter.","saga":{"chapters":[
            {"number":{{number}},"line":"{{numeral}} — Gain an ability.","action":"grantLandActivation",
             "cost":"{2}","tap":{{tap}},"kind":"construct"} ]} }
            """));
        Assert.Contains("saga.chapters", error.Message);
    }
}
