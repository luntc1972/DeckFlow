using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises mana expiration and event isolation across phases and turns.</summary>
public sealed class GoldfishTimingTests
{
    private static readonly GoldfishCard Swamp = new()
    {
        Name = "Swamp",
        IsLand = true,
        HasLandFace = true,
        IsBasicLand = true,
        EntersUntapped = true,
        IsModelled = true,
        Types = CardType.Land,
        LandMana = new(ManaColor.Black, 1),
        LandTypes = ManaColor.Black
    };

    private static readonly GoldfishApproximation Counter =
        new(0, GoldfishApproximationInput.SpellsCastThisTurn, 1, 1, null, null);

    /// <summary>Prevents a precombat ritual's surplus mana from funding a postcombat cast.</summary>
    [Fact]
    public void Run_PrecombatRitual_CannotPayAfterCombat()
    {
        GoldfishCard ritual = new()
        {
            Name = "Dark Ritual",
            IsModelled = true,
            ManaValue = 1,
            Types = CardType.Instant,
            CastingCost = new Cost { Symbols = [new Symbol(ManaColor.Black)] },
            RitualMana = new Mana(ManaColor.Black, 3)
        };
        GoldfishDeck deck = new([new GoldfishCard { Name = "Inert" }], [ritual, .. Enumerable.Repeat(Swamp, 98)], []);
        TableGame game = new([deck, deck, deck, deck], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });
        GoldfishPlayer player = game.Seats[0].Player;
        GoldfishMana other = game.Seats[1].Player.Mana;
        using CancellationTokenSource stop = new();
        Assert.Throws<OperationCanceledException>(() => game.Run(stop.Token, active =>
        {
            Assert.Equal(1, game.Round);
            if (game.Turn == 1)
            {
                player.Draw(1);
                player.Driver.AfterDraw();
                int id = player.Hand.Single(i => player.Card(i).Name == ritual.Name);
                Assert.True(player.Policy.PlayLand());
                Assert.True(player.Mana.Pay(ritual.CastingCost));
                Assert.True(player.Cast(id));
                Assert.Equal(3, player.Mana.Available);
                other.Treasure = 1;
                other.Float(ritual.RitualMana);

                player.Driver.SetMainPhase(false);
                Assert.Equal(0, player.Mana.Available);
                Assert.Equal(1, other.Available);
                GoldfishCombat.Attack(player);
                other.Float(ritual.RitualMana);
                player.Driver.SetMainPhase(true);
                Assert.True(active.MainPhase);
                Assert.Equal(0, player.Mana.Available);
                Assert.False(player.Mana.Pay(ritual.CastingCost, spend: false));
                Assert.Equal(1, other.Available);
                Assert.True(Assert.Single(player.Board).Tapped);
                Assert.Equal(1, player.ResolveAmount(Counter, null));
                return;
            }

            Assert.Equal(2, game.Turn);
            Assert.Equal(0, player.ResolveAmount(Counter, null));
            Assert.Equal(1, other.Treasure);
            stop.Cancel();
            stop.Token.ThrowIfCancellationRequested();
        }));
    }

    /// <summary>Expires the surplus from a three-mana source across the phase boundary.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlayOwnTurn_ThreeManaSource_ExpiresSurplusBetweenPhases(bool spendBeforeCombat)
    {
        GoldfishCard source = Swamp with { LandMana = new Mana(ManaColor.Black, 3) };
        GoldfishCard commander = new()
        {
            Name = "Test creature",
            CastingCost = new Cost { Generic = 1 },
            ManaValue = 1,
            IsCreature = true,
            IsPermanent = true,
            IsModelled = true,
            Types = CardType.Creature,
            Power = 1
        };
        GoldfishCard blank = new() { Name = "Blank", CastingCost = new Cost { IsPayable = false } };
        GoldfishDeck deck = new([spendBeforeCombat ? commander : blank], Enumerable.Repeat(source, 99).ToArray(), []);
        TableGame game = new([deck, deck, deck, deck], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });
        using CancellationTokenSource stop = new();
        Assert.Throws<OperationCanceledException>(() => game.Run(stop.Token, active =>
        {
            GoldfishPlayer player = active.Player;
            player.Clues = 1;
            player.PlayOwnTurn();

            // A precombat cast leaves two mana that would pay for the Clue if carried over.
            // With no cast, the postcombat Clue payment leaves one mana until the end step.
            Assert.Equal(spendBeforeCombat, player.CommanderInPlay[0]);
            Assert.True(Assert.Single(player.Board, permanent => permanent.Land).Tapped);
            Assert.Equal(spendBeforeCombat ? 1 : 0, player.Clues);
            Assert.False(active.MainPhase);
            Assert.Equal(0, player.Mana.Available);
            stop.Cancel();
            stop.Token.ThrowIfCancellationRequested();
        }));
    }

    /// <summary>Resets the spell count for consecutive turns even within one table round.</summary>
    [Fact]
    public void BeginTriggerTurn_ConsecutiveTurnsInSameRound_ResetSpellCount()
    {
        GoldfishDeck deck = new([new GoldfishCard { Name = "Inert" }], Enumerable.Repeat(Swamp, 99).ToArray(), []);
        GoldfishGame game = new(deck, PodProfile.ForBracket(3), 7, 0, null, new GoldfishScript { PlayerSeat = 0 });
        GoldfishPlayer player = game.Player!;
        player.BeginTriggerTurn();
        player.TakeFromOrigin(0);
        Assert.Equal(1, player.ResolveAmount(Counter, null));

        player.BeginTriggerTurn();

        Assert.Equal(0, player.ResolveAmount(Counter, null));
    }

    /// <summary>Expires floating mana at combat without changing the state of its sources.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SetMainPhase_SoloCombatBoundary_ExpiresOnlyFloatingMana(bool enteringMain)
    {
        GoldfishDeck deck = new([new GoldfishCard { Name = "Inert" }], Enumerable.Repeat(Swamp, 99).ToArray(), []);
        GoldfishGame game = new(deck, PodProfile.ForBracket(3), 7, 0, null, new GoldfishScript { PlayerSeat = 0 });
        GoldfishPlayer player = game.Player!;
        player.Mana.Treasure = 1;
        player.Mana.Float(new Mana(ManaColor.Black, 3));

        player.Driver.SetMainPhase(enteringMain);

        Assert.Equal(1, player.Mana.Available);
        Assert.Equal(1, player.Mana.Treasure);
    }

    /// <summary>Keeps the prior own turn's casts out of the first rival cast's turn count.</summary>
    [Fact]
    public void Play_FirstRivalCast_IgnoresOwnPreviousTurnWithinRound()
    {
        GoldfishCard listener = new()
        {
            Name = "Listener",
            IsPermanent = true,
            IsModelled = true,
            Types = CardType.Artifact,
            Effects = [new Effect(EffectKind.Investigate, Trigger.OpponentCastsSpell, 1) { Approximation = Counter }]
        };
        GoldfishDeck deck = new([listener], Enumerable.Repeat(Swamp, 99).ToArray(), []);
        using CancellationTokenSource stop = new();
        GoldfishGame? game = null;
        int count = -1;
        // Captures the timing observation for the scripted turn.
        double Observe(int seat)
        {
            // The draw roll precedes this rival’s cast and follows the previous rival’s triggers.
            if (game is not null && game.Rivals[seat].Pressure == 1)
            {
                GoldfishPlayer player = game.Player!;
                Assert.Equal(1, game.Turn);
                if (seat == 0)
                {
                    Assert.Equal(1, player.CardsTakenFromOrigin);
                    Assert.Contains(player.Board, permanent => permanent.Card == listener);
                    count = player.ResolveAmount(Counter, null);
                }
                if (seat == 1)
                {
                    Assert.Equal((0, 0), (count, player.Clues));
                    stop.Cancel();
                    stop.Token.ThrowIfCancellationRequested();
                }
            }
            return 0.99;
        }

        game = new GoldfishGame(deck, PodProfile.ForBracket(3), 7, 0, null, new GoldfishScript
        {
            KeepOpeningHand = true,
            KeepDeckOrder = true,
            PlayerSeat = 0,
            RivalWinTurn = 20,
            RivalAnswers = Enumerable.Range(0, 3).Select(_ => new GoldfishRival.Answer[99]).ToArray(),
            RivalRoll = Observe
        });
        Assert.Throws<OperationCanceledException>(() => game.Play(stop.Token));
    }
}
