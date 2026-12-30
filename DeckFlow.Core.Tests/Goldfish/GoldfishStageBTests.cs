using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks artifact tokens and opponent spell triggers in scripted goldfish games.</summary>
public sealed class GoldfishStageBTests
{
    /// <summary>Each token has its own cost, result and typed events.</summary>
    [Theory]
    [InlineData("Clue", 2, 1, 0)]
    [InlineData("Food", 2, 0, 3)]
    [InlineData("Blood", 1, 0, 0)]
    public void UsesArtifactTokens(string token, int cost, int handChange, int lifeChange)
    {
        var type = Enum.Parse<GoldfishTokenType>(token);
        var game = Solo(
            new Effect(EffectKind.LifeGain, Trigger.TokenMade, 1) { TokenType = type },
            new Effect(EffectKind.LifeGain, Trigger.TokenSacrificed, 2),
            new Effect(EffectKind.LifeGain, Trigger.TokenSacrificed, 9) { TokenType = GoldfishTokenType.Treasure });
        GoldfishPlayer player = game.Player!;
        game.Life = 50;
        player.MakeTokens(type, 1);
        Assert.Equal(51, game.Life);
        Assert.Equal(1, player.TokenCount(type));
        int hand = player.Hand.Count;
        int cardsLeft = player.Library.Length;
        player.Mana.Float(new Mana(GoldfishMana.AnyColor, cost - 1));

        player.UseTokens(type);
        Assert.Equal(1, player.TokenCount(type));
        Assert.Equal(hand, player.Hand.Count);
        Assert.Equal(cardsLeft, player.Library.Length);

        player.Mana.Float(new Mana(GoldfishMana.AnyColor, 1));
        player.UseTokens(type);
        Assert.Equal(0, player.Mana.Available);
        Assert.Equal(0, player.TokenCount(type));
        Assert.Equal(hand + handChange, player.Hand.Count);
        Assert.Equal(type == GoldfishTokenType.Food ? cardsLeft : cardsLeft - 1, player.Library.Length);
        Assert.Equal(53 + lifeChange, game.Life);
    }

    /// <summary>Blood needs a discard, and neither draw token is used with an empty library.</summary>
    [Fact]
    public void DrawTokensNeedCards()
    {
        var game = Solo();
        GoldfishPlayer player = game.Player!;
        player.MakeTokens(GoldfishTokenType.Blood, 1);
        player.MakeTokens(GoldfishTokenType.Clue, 1);
        player.Mana.Float(new Mana(GoldfishMana.AnyColor, 3));
        player.Hand.Clear();
        player.UseTokens(GoldfishTokenType.Blood);
        Assert.Equal(1, player.TokenCount(GoldfishTokenType.Blood));
        Assert.Equal(3, player.Mana.Available);

        while (player.TopCard >= 0)
        {
            player.Draw(1);
        }

        player.UseTokens(GoldfishTokenType.Blood);
        player.UseClues();
        Assert.Equal(1, player.TokenCount(GoldfishTokenType.Blood));
        Assert.Equal(1, player.Clues);
        Assert.Equal(3, player.Mana.Available);
        Assert.False(game.Finished);
    }

    /// <summary>Treasure creates and sacrifices three times, with no sacrifice on a trial payment.</summary>
    [Fact]
    public void TreasureEventsFollowCommittedPayments()
    {
        var game = Solo(
            new Effect(EffectKind.LifeGain, Trigger.TokenMade, 1) { TokenType = GoldfishTokenType.Treasure },
            new Effect(EffectKind.LifeGain, Trigger.TokenSacrificed, 2) { TokenType = GoldfishTokenType.Treasure });
        GoldfishPlayer player = game.Player!;
        GoldfishEffects.ApplyEffect(player, new Effect(EffectKind.Treasure, Trigger.Resolution, 3), source: null);
        Assert.Equal(43, game.Life);
        var cost = new Cost { Symbols = [new(ManaColor.Blue), new(ManaColor.Red), new(ManaColor.Green)] };

        Assert.True(player.Mana.Pay(cost, spend: false));
        Assert.False(player.Mana.Pay(cost with { Generic = 1 }));
        player.Fire(Trigger.EndStep);
        Assert.Equal(43, game.Life);
        Assert.Equal(3, player.Mana.Treasure);

        Assert.True(player.Mana.Pay(cost));
        Assert.Equal(0, player.Mana.Treasure);
        player.Fire(Trigger.EndStep);
        Assert.Equal(49, game.Life);
    }

    /// <summary>A token-making trigger cannot repeat along its own trigger chain.</summary>
    [Fact]
    public void TokenMakingLoopEnds()
    {
        var game = Solo(new Effect(EffectKind.Food, Trigger.TokenMade, 1) { TokenType = GoldfishTokenType.Food });
        GoldfishPlayer player = game.Player!;
        player.MakeTokens(GoldfishTokenType.Food, 1);
        Assert.Equal(2, player.TokenCount(GoldfishTokenType.Food));
    }

    /// <summary>Each living rival contributes one roll on its turn, with no casts in solo play.</summary>
    [Fact]
    public void RivalCastingUsesRateAndChance()
    {
        var certain = WithOpponentCasts(1);
        for (int seat = 0; seat < 3; seat++)
        {
            certain.RivalTurn(seat);
        }

        GoldfishPlayer player = certain.Player!;
        Assert.Equal(3, player.Clues);
        certain.Rivals[1].Life = 0;
        certain.RivalTurn(1);
        Assert.Equal(3, player.Clues);

        var solo = Solo(OpponentCastEffect(1));
        for (int seat = 0; seat < 3; seat++)
        {
            solo.RivalTurn(seat);
        }

        Assert.Equal(0, solo.Player!.Clues);

        int count = 0;
        const int games = 1_000;
        for (int seed = 0; seed < games; seed++)
        {
            var half = WithOpponentCasts(.5m, seed);
            for (int seat = 0; seat < 3; seat++)
            {
                half.RivalTurn(seat);
            }

            count += half.Player!.Clues;
        }

        Assert.InRange((double)count / games, 1.42, 1.58);
    }

    /// <summary>Other seats' casts count once, including the spell a counterspell stops.</summary>
    [Fact]
    public void TableCountsCounteredSpellsAnswersAndComboSpells()
    {
        var observer = Listener(OpponentCastEffect(1));
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Body("Threat", 8, 5)], []);
        decks[1] = Deck([Blank], [Spell("Combo spell", 0)]);
        decks[2] = Deck([Blank], [Interaction("Counter target spell."), Island,
            Interaction("Destroy target creature.")]);
        decks[3] = Deck([observer], [Spell("Own spell", 0)]);
        TableGame game = Game(decks);
        GoldfishPlayer watcher = game.Seats[3].Player;
        game.Run(default, seat =>
        {
            if (game.Round != 4)
            {
                return;
            }

            if (seat.Position == 2)
            {
                watcher.Resolve(0);
                Prepare(seat, 1, 2);
            }

            if (seat.Position == 0)
            {
                var target = TableTestDecks.AddCreature(seat, Body("Target", 6, 0));
                Assert.False(seat.Player.Cast(0));
                Assert.Equal(1, seat.SpellsCountered);
                Assert.Equal(2, watcher.Clues);
                var responder = game.Seats[2];
                responder.Player.Hand.Add(3);
                responder.Player.Mana.Float(new Mana(ManaColor.Blue, 1));
                Assert.True(TableGame.TryInstantRemoval(responder, seat, target));
                Assert.Equal(3, watcher.Clues);
            }

            if (seat.Position == 3)
            {
                Assert.True(watcher.Cast(1, free: true));
                Assert.Equal(3, watcher.Clues);
            }

            if (seat.Position == 1)
            {
                seat.Player.Hand.Add(1);
                Assert.True(seat.Player.Driver.ResolveComboPieces([1], null, []));
                Assert.Equal(4, watcher.Clues);
            }
        });
    }

    /// <summary>A response is cast before its controller's queued reaction can eliminate them.</summary>
    [Fact]
    public void OpponentCastTriggerWaitsForTheCounterspell()
    {
        GoldfishDeck[] decks = TableTestDecks.Create();
        decks[0] = Deck([Body("Threat", 8, 5)], []);
        decks[2] = Deck([Listener(new Effect(EffectKind.LifeLoss, Trigger.OpponentCastsSpell, 1)
        {
            Approximation = new(1, null, 0, 1, null, null),
        })], [Interaction("Counter target spell."), Island]);
        TableGame game = Game(decks);
        game.Run(default, seat =>
        {
            if (game.Round != 4)
            {
                return;
            }

            if (seat.Position == 2)
            {
                seat.Life = 1;
                seat.Player.Resolve(0);
                Prepare(seat, 1, 2);
            }

            if (seat.Position == 0)
            {
                Assert.False(seat.Player.Cast(0));
                Assert.Equal(1, seat.SpellsCountered);
                Assert.Equal(1, game.Seats[2].CounterspellsUsed);
                Assert.NotNull(game.Seats[2].Loss);
            }
        });
    }

    /// <summary>Builds an opponent-cast effect fixture for the specified outcome.</summary>
    private static Effect OpponentCastEffect(decimal chance) =>
        new(EffectKind.Investigate, Trigger.OpponentCastsSpell, 1)
        {
            Approximation = new(1, null, 0, chance, null, null),
        };

    /// <summary>Creates a permanent that listens to an opponent's casts.</summary>
    private static GoldfishCard Listener(params Effect[] effects) => Blank with
    {
        IsPermanent = true,
        Effects = effects,
    };

    /// <summary>Runs the stage-B setup in a solo game.</summary>
    private static GoldfishGame Solo(params Effect[] effects)
    {
        var game = new GoldfishGame(Deck([Listener(effects)], []), null, 1, 0, null,
            new GoldfishScript { KeepOpeningHand = true });
        GoldfishPlayer player = game.Player!;
        player.Open();
        player.Resolve(0);
        return game;
    }

    /// <summary>Runs the scenario with the specified opposing cast events.</summary>
    private static GoldfishGame WithOpponentCasts(decimal chance, int seed = 1)
    {
        var deck = Deck([Listener(OpponentCastEffect(chance))], []);
        var game = new GoldfishGame(deck, PodProfile.ForBracket(3), seed, 0, null);
        game.Player!.Resolve(0);
        return game;
    }
}
