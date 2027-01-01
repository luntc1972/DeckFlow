using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Tracks the selected graveyard object from trigger placement through resolution.</summary>
public sealed class MysticSanctuaryTests
{
    private const string Sanctuary = "Mystic Sanctuary";
    private const string LocalLand = "Recall spring";

    [Theory]
    [InlineData(false, 3, false, true)]
    [InlineData(true, 3, false, true)]
    [InlineData(false, 2, false, false)]
    [InlineData(true, 3, true, false)]
    public void EnterLand_OnlyUntappedEntry_ReturnsOneEligibleSpell(bool stack, int islands, bool forced, bool returns)
    {
        OnTable(stack, Sanctuary, GoldfishCardRules.Default, islands, (player, pilot) =>
        {
            player.DiscardCard(5);
            player.DiscardCard(6);
            int top = player.TopCard;
            Place(player, 1, forced);
            pilot?.FinishModelAction();
            Assert.Equal(returns ? 6 : top, player.TopCard);
            Assert.Equal(!returns, player.Graveyard.Contains(6));
            Assert.Contains(5, player.Graveyard);
        });
    }

    [Fact]
    public void EnterLand_DisabledDefinition_NoNativeRecovery()
    {
        var rules = LocalRules("""{"card":"Mystic Sanctuary","enabled":false}""");
        OnTable(true, Sanctuary, rules, 3, (player, pilot) =>
        {
            player.DiscardCard(5);
            Place(player, 1);
            pilot!.FinishModelAction();
            Assert.Contains(5, player.Graveyard);
        });
    }

    [Fact]
    public void EnterLand_StackSelectsTargetAtPlacement_KeepsThatTargetAfterSourceLeaves()
    {
        bool responded = false;
        OnTable(true, Sanctuary, GoldfishCardRules.Default, 3, (player, pilot) =>
        {
            player.DiscardCard(5);
            Place(player, 1);
            // Before the next state check, a better legal target reaches the graveyard.
            player.DiscardCard(6);
            pilot!.FinishModelAction();
            Assert.True(responded);
            Assert.Equal(6, player.TopCard);
            Assert.Contains(5, player.Graveyard);
        }, player =>
        {
            if (!responded)
            {
                responded = true;
                Assert.Contains(6, player.Graveyard);
                player.Remove(player.Board.Single(piece => piece.Id == 1));
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EnterLand_TargetChangesZones_DoesNotRecoverItOrChooseAnother(bool returns)
    {
        bool moved = false;
        OnTable(true, Sanctuary, GoldfishCardRules.Default, 3, (player, pilot) =>
        {
            player.DiscardCard(5);
            player.DiscardCard(6);
            int top = player.TopCard;
            Place(player, 1);
            pilot!.FinishModelAction();
            Assert.True(moved);
            Assert.Equal(top, player.TopCard);
            Assert.Contains(5, player.Graveyard);
            Assert.Equal(returns, player.Graveyard.Contains(6));
            Assert.Contains(pilot.Trace, value => value.EndsWith("AllTargetsIllegal", StringComparison.Ordinal));
        }, player =>
        {
            if (!moved)
            {
                moved = true;
                Assert.True(player.TakeFromGraveyard(6));
                if (returns)
                {
                    player.RecordGraveyardCard(6);
                }
            }
        });
    }

    [Fact]
    public void EnterLand_NoEligibleTarget_OnlyRemovesTargetedTriggerFromBatch()
    {
        OnTable(true, Sanctuary, GoldfishCardRules.Default, 3, (player, pilot) =>
        {
            player.DiscardCard(5);
            Assert.True(player.TakeFromGraveyard(5));
            double life = player.Driver.Life;
            int top = player.TopCard;
            Place(player, 1);
            Place(player, 7);
            pilot!.FinishModelAction();
            Assert.Equal(life + 1, player.Driver.Life);
            Assert.Equal(top, player.TopCard);
            Assert.Contains(pilot.Trace, value => value.EndsWith("AllTargetsIllegal", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void EnterLand_MixedControllers_ResolvesNonactiveTriggerBeforeActiveGraveyardTarget()
    {
        GoldfishPlayer? opponent = null;
        bool observedGain = false;
        bool responded = false;
        double life = 0;
        OnTable(true, Sanctuary, GoldfishCardRules.Default, 3, (player, pilot) =>
        {
            opponent = ((TableGame.Seat)player.Driver).Game.Seats[1].Player;
            life = opponent.Driver.Life;
            player.DiscardCard(5);
            // Capture in reverse player order. The nonactive trigger still goes above the active trigger.
            Place(opponent, 7);
            Place(player, 1);
            pilot!.FinishModelAction();
            Assert.True(observedGain);
            Assert.Equal(5, player.TopCard);
            Assert.Contains(6, player.Graveyard);
        }, player =>
        {
            if (!responded)
            {
                responded = true;
                // A better candidate reaching the graveyard after placement cannot replace the original target.
                player.DiscardCard(6);
            }
            if (opponent!.Driver.Life == life + 1 && player.Graveyard.Contains(5))
            {
                observedGain = true;
            }
        }, mirror: true);
    }

    [Theory]
    [InlineData(false, "accept")]
    [InlineData(true, "accept")]
    [InlineData(true, "decline")]
    public void EnterLand_LocalInstantFilter_OffersResponseEvenWhenDeclining(bool stack, string choice)
    {
        var rules = LocalRules($$"""
            {"card":"Recall spring","note":"Only instants.","landTrigger":{
              "when":"enters","action":"graveyardToTop","find":{"types":["instant"]},"choice":"{{choice}}" } }
            """);
        bool responded = false;
        OnTable(stack, LocalLand, rules, 0, (player, pilot) =>
        {
            player.DiscardCard(5);
            player.DiscardCard(6);
            int top = player.TopCard;
            Place(player, 1);
            pilot?.FinishModelAction();
            Assert.Equal(stack, responded);
            Assert.Equal(choice == "accept" ? 5 : top, player.TopCard);
            Assert.Contains(6, player.Graveyard);
        }, _ => responded = true);
    }

    [Theory]
    [InlineData(""" "count":2, "choice":"accept" """)]
    [InlineData(""" "find":{}, "choice":"accept" """)]
    [InlineData(""" "find":{"anyOf":[{"subtypes":["Elf"]},{"types":["instant"]}]}, "choice":"accept" """)]
    [InlineData(""" "find":{"anyOf":[{},{"types":["instant"]}]}, "choice":"accept" """)]
    [InlineData(""" "find":{"types":["instant"]}, "choice":"maybe" """)]
    [InlineData(""" "find":{"types":["instant"]}, "choice":"accept", "count":1 """)]
    public void Load_InvalidGraveyardRule_RejectsEntry(string fields)
    {
        Assert.Throws<InvalidDataException>(() => LocalRules($$"""
            {"card":"Recall spring","note":"Invalid.","landTrigger":{
              "when":"enters","action":"graveyardToTop",{{fields}} } }
            """));
    }

    private static void Place(GoldfishPlayer player, int id, bool forced = false)
    {
        Assert.True(player.Hand.Remove(id));
        player.EnterLand(id, forced);
    }

    private static void OnTable(bool stack, string name, GoldfishCardRules rules, int islands,
        Action<GoldfishPlayer, GoldfishStackPilot?> check, Action<GoldfishPlayer>? beforePriority = null, bool mirror = false)
    {
        var decks = TableTestDecks.Create();
        var island = Land with { Name = "Island", LandTypes = ManaColor.Blue };
        var source = island with { Name = name, IsBasicLand = false };
        var instant = Spell("One", 1) with { Types = CardType.Instant };
        var sorcery = Spell("Four", 4) with { Types = CardType.Sorcery };
        var other = Land with { Name = "Earth, Sector 001" };
        decks[0] = Deck([Blank], [source, island, island, island, instant, sorcery, other]) with { CardRules = rules };

        if (mirror)
        {
            decks[1] = decks[0];
        }
        GoldfishPlayer? observer = null;
        var pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            RecordTrace = true,
            BeforePriority = _ =>
            {
                if (observer is not null)
                {
                    beforePriority?.Invoke(observer);
                }
            },
        } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                for (int i = 0; i < islands; i++)
                {
                    Place(seat.Player, 2 + i);
                }
                observer = seat.Player;
                check(seat.Player, pilot);
                observer = null;
                ran = true;
            }
        });
        Assert.True(ran);
    }
}
