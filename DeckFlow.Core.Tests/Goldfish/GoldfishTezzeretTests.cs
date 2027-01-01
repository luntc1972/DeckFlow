using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishTezzeretTests
{
    private const string Captain = "Tezzeret, Cruel Captain";
    private const string Entry = "Whenever an artifact you control enters, put a loyalty counter on Tezzeret.";
    private const string Untap = "0: Untap target artifact or creature. If it's an artifact creature, put a +1/+1 counter on it.";
    private const string Search = "−3: Search your library for an artifact card with mana value 1 or less, reveal it, put it into your hand, then shuffle.";
    private const string Printed = Entry + "\n" + Untap + "\n" + Search;
    private const string Local = """
        {
          "card":"Navigator",
          "note":"Gain two loyalty and find an artifact.",
          "rules":[
            {"line":"Whenever an artifact you control enters, put two loyalty counters on Navigator.","when":"artifactEnters",
             "do":[{"action":"addSourceCounters","counter":"loyalty","count":2}]}
          ],
          "loyalty":[
            {"cost":-2,"action":"searchLibrary","find":{"types":["artifact"]},"maximumManaValue":2,"to":"hand","require":"libraryMatch",
             "line":"-2: Search your library for an artifact card with mana value 2 or less, reveal it, put it into your hand, then shuffle."}
          ]
        }
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Enter_ArtifactAndTokenBatch_OncePerArtifactWithAdditionalTriggers(bool stack)
    {
        Play(Read(), stack, (active, source, pilot) =>
        {
            var player = active.Player;
            Assert.Equal(4, source.LoyaltyCounters);
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(5, source.LoyaltyCounters);
            Assert.True(player.Cast(3, free: true));
            Assert.Equal(6, source.LoyaltyCounters);
            Assert.True(player.Cast(4, free: true));
            Assert.True(player.Cast(5, free: true));
            Assert.Equal(6, source.LoyaltyCounters);
            Assert.True(player.Hand.Remove(6));
            player.EnterLand(6);
            pilot?.FinishModelAction();
            Assert.Equal(8, source.LoyaltyCounters);
            player.MakeTokens(GoldfishTokenType.Treasure, 3);
            pilot?.FinishModelAction();
            Assert.Equal(14, source.LoyaltyCounters);
            Assert.Equal(3, player.Mana.Treasure);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_SearchBeforeUntap_PaysOnceThenFindsOnlyLegalCardAndNotifiesOpponent(bool stack)
    {
        Play(Read(), stack, (active, source, pilot) =>
        {
            var player = active.Player;
            var target = AddCreature(active, Automaton());
            target.Tapped = true;
            var rival = active.Game.Seats[1];
            int hand = rival.Player.Hand.Count;
            source.LoyaltyCounters = 3;
            player.ActivateCardModels();
            Assert.True(source.Removed);
            Assert.Equal(0, source.LoyaltyCounters);
            Assert.True(target.Tapped);
            Assert.Contains(9, player.Hand);
            Assert.DoesNotContain(8, player.Hand);
            Assert.Equal(hand + 1, rival.Player.Hand.Count);
        }, includeCheap: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_NoAffordableSearchResult_UntapsAndOnlyGrowsAnArtifactCreatureOnce(bool stack)
    {
        Play(Read(), stack, (active, source, pilot) =>
        {
            var ordinary = AddCreature(active, Creature("Helper", 3));
            ordinary.Tapped = true;
            var target = AddCreature(active, Automaton() with { OracleText = "Hexproof" });
            target.Tapped = true;
            active.Player.ActivateCardModels();
            active.Player.ActivateCardModels();
            Assert.Equal(4, source.LoyaltyCounters);
            Assert.False(target.Tapped);
            Assert.True(ordinary.Tapped);
            Assert.Equal(1, target.PowerCounters);
            Assert.DoesNotContain(8, active.Player.Hand);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_ShroudedArtifactCreature_UntapsOrdinaryCreatureWithoutCounter(bool stack)
    {
        Play(Read(), stack, (active, source, pilot) =>
        {
            var hidden = AddCreature(active, Automaton() with { OracleText = "Shroud" });
            var ordinary = AddCreature(active, Creature("Helper", 3));
            hidden.Tapped = ordinary.Tapped = true;
            active.Player.ActivateCardModels();
            Assert.True(hidden.Tapped);
            Assert.False(ordinary.Tapped);
            Assert.Equal(0, hidden.PowerCounters + ordinary.PowerCounters);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Activate_NoncreatureArtifact_UntapsWithoutReceivingCounter(bool stack)
    {
        Play(Read(), stack, (active, source, pilot) =>
        {
            Assert.True(active.Player.Cast(2, free: true));
            var rock = active.Player.Board.Single(piece => piece.Id == 2);
            rock.Tapped = true;
            active.Player.ActivateCardModels();
            Assert.False(rock.Tapped);
            Assert.Equal(0, rock.PowerCounters);
            Assert.Equal(5, source.LoyaltyCounters);
        });
    }

    [Fact]
    public void Enter_SourceReentersBeforeTriggerResolves_OldTriggerDoesNotFollowIt()
    {
        Action? before = null;
        Play(Read(), true, (active, source, pilot) =>
        {
            var player = active.Player;
            var replacement = new Permanent(source.Card, source.Id, 1, false, false, 0);
            before = () =>
            {
                if (!player.Board.Any(p => p.Id == 2))
                {
                    return;
                }
                before = null;
                player.RemoveFromBoard(source);
                player.Board.Add(replacement);
            };
            Assert.True(player.Cast(2, free: true));
            Assert.Null(before);
            Assert.Equal(4, replacement.LoyaltyCounters);
        }, beforePriority: () => before?.Invoke());
    }

    [Fact]
    public void Activate_TargetLeavesBeforeResolution_CannotRetargetOrUseAnotherMode()
    {
        Action? before = null;
        Play(Read(), true, (active, source, pilot) =>
        {
            var player = active.Player;
            var first = AddCreature(active, Automaton());
            var spare = AddCreature(active, Automaton());
            first.Tapped = spare.Tapped = true;
            before = () =>
            {
                before = null;
                Assert.True(first.Tapped);
                player.RemoveFromBoard(first);
            };
            player.ActivateCardModels();
            Assert.Null(before);
            Assert.Equal(StackOutcome.AllTargetsIllegal, pilot!.RootOutcome);
            player.ActivateCardModels();
            Assert.True(spare.Tapped);
            Assert.Equal(0, spare.PowerCounters);
        }, beforePriority: () => before?.Invoke());
    }

    [Fact]
    public void Activate_SearchResultLeavesLibraryAfterPayment_StillSearchesWithoutSelectingOldResult()
    {
        Action? before = null;
        Play(Read(), true, (active, source, pilot) =>
        {
            var player = active.Player;
            int hand = active.Game.Seats[1].Player.Hand.Count;
            before = () =>
            {
                before = null;
                Assert.Equal(1, source.LoyaltyCounters);
                Assert.DoesNotContain(9, player.Hand);
                player.Draw(2);
            };
            player.ActivateCardModels();
            Assert.Null(before);
            Assert.Single(player.Hand, id => id == 9);
            Assert.Equal(hand + 1, active.Game.Seats[1].Player.Hand.Count);
        }, includeCheap: true, beforePriority: () => before?.Invoke());
    }

    [Fact]
    public void Activate_AlternateNameAndAmounts_UsesLocalDefinition()
    {
        string text = Entry.Replace("a loyalty counter", "two loyalty counters").Replace("Tezzeret", "Navigator")
            + "\n" + Search.Replace("−3", "−2").Replace("1 or less", "2 or less");
        Play(Read("Navigator", text, Local), true, (active, source, pilot) =>
        {
            Assert.True(active.Player.Cast(2, free: true));
            Assert.Equal(6, source.LoyaltyCounters);
            active.Player.ActivateCardModels();
            Assert.Equal(4, source.LoyaltyCounters);
            Assert.Contains(8, active.Player.Hand);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Activate_DisabledOrUnprinted_NoNameFallback(bool disabled)
    {
        var card = disabled ? Read(local: """{"card":"Tezzeret, Cruel Captain","enabled":false}""") : Read(text: "");
        Play(card, false, (active, source, pilot) =>
        {
            var helper = AddCreature(active, Automaton());
            helper.Tapped = true;
            Assert.True(active.Player.Cast(2, free: true));
            active.Player.ActivateCardModels();
            Assert.True(helper.Tapped);
            Assert.Equal(4, source.LoyaltyCounters);
            Assert.DoesNotContain(9, active.Player.Hand);
        }, includeCheap: true);
    }

    [Theory]
    [InlineData("maximumManaValue\":2", "maximumManaValue\":3")]
    [InlineData("libraryMatch", "unknown")]
    [InlineData("hand", "battlefield")]
    [InlineData("artifact\"]", "creature\"]")]
    public void Read_InvalidLibraryChoice_RejectsDocument(string from, string to) =>
        Assert.Throws<InvalidDataException>(() => GoldfishMerchantTests.LocalRules(Local.Replace(from, to)));

    private static GoldfishCard Automaton() =>
        Creature("Automaton", 2) with { Types = CardType.Artifact | CardType.Creature };

    private static GoldfishCard Read(string name = Captain, string text = Printed, string? local = null)
    {
        var source = Card(name, "Legendary Planeswalker", text, "{3}", 3) with { Loyalty = "4" };
        return GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = source, Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: local is null ? GoldfishCardRules.Default : GoldfishMerchantTests.LocalRules(local))
            .Library.Single(card => card.Name == name);
    }

    private static void Play(GoldfishCard walker, bool stack, Action<TableGame.Seat, Permanent, GoldfishStackPilot?> act,
        bool includeCheap = false, Action? beforePriority = null)
    {
        var decks = TableTestDecks.Create();
        var rock = Spell("Rock", 2) with { Types = CardType.Artifact, IsPermanent = true, ManaValue = 2 };
        decks[0] = Deck([Blank], [walker, rock, Automaton(), Creature("Scout", 1), GoldfishStaticGrantTests.EntrySource,
            Land with { Types = CardType.Land | CardType.Artifact }, Blank, rock,
            includeCheap ? rock with { Name = "Trinket", ManaValue = 1 } : Blank]);
        var archivist = Profile(Card("Archivist of Oghma", "Creature",
            "Whenever an opponent searches their library, you gain 1 life and draw a card.")).Library.Single(card => card.Name == "Archivist of Oghma");
        decks[1] = Deck([Blank], [archivist]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => beforePriority?.Invoke() } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                AddCreature(game.Seats[1], archivist);
                Assert.True(active.Player.Cast(1, free: true));
                act(active, Assert.Single(active.Player.Board), pilot);
                Assert.Null(pilot?.StopReason);
            }
        });
    }
}
