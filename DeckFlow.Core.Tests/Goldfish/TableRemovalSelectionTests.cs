using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks the life budget for a chosen removal target before committing resources.</summary>
public sealed class TableRemovalSelectionTests
{
    private const string Drain = "Whenever this creature or another creature you control dies, each opponent loses 1 life and you gain 1 life.";

    /// <summary>The pilot keeps casting other spells even when the death trigger makes removal lethal.</summary>
    [Theory]
    [InlineData("Hero's Downfall", "{1}{B}{B}", 3, "Destroy target creature or planeswalker.", 1, false, false)]
    [InlineData("Hero's Downfall", "{1}{B}{B}", 3, "Destroy target creature or planeswalker.", 1, false, true)]
    [InlineData("Hero's Downfall", "{1}{B}{B}", 3, "Destroy target creature or planeswalker.", 2, true, false)]
    [InlineData("Hero's Downfall", "{1}{B}{B}", 3, "Destroy target creature or planeswalker.", 2, true, true)]
    [InlineData("Terminate", "{B}{R}", 2, "Destroy target creature. It can't be regenerated.", 1, false, false)]
    [InlineData("Terminate", "{B}{R}", 2, "Destroy target creature. It can't be regenerated.", 1, false, true)]
    [InlineData("Beast Within", "{2}{G}", 3, "Destroy target permanent. Its controller creates a 3/3 green Beast creature token.", 1, false, false)]
    [InlineData("Beast Within", "{2}{G}", 3, "Destroy target permanent. Its controller creates a 3/3 green Beast creature token.", 1, false, true)]
    [InlineData("Infernal Grasp", "{1}{B}", 2, "Destroy target creature. You lose 2 life.", 3, false, false)]
    [InlineData("Infernal Grasp", "{1}{B}", 2, "Destroy target creature. You lose 2 life.", 3, false, true)]
    public void CastNext_WithRemovalAgainstCutthroat_CastsOtherSpellsRegardless(string name, string manaCost, int manaValue,
        string oracle, int life, bool castsRemoval, bool stack)
    {
        Run(stack, Read(name, "Instant", oracle, manaCost, manaValue), life, (caster, rival) =>
        {
            var player = caster.Player;
            int librarySize = player.Library.Length;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (player.Policy.CastNext() != GoldfishCastResult.Progress)
                {
                    break;
                }
            }

            Assert.Contains(player.Board, p => p.Id == 2);
            Assert.DoesNotContain(2, player.Hand);
            Assert.DoesNotContain(3, player.Hand);
            Assert.Equal(librarySize - 2, player.Library.Length);
            Assert.Equal(!castsRemoval, player.Hand.Contains(1));
            Assert.Equal(!castsRemoval, rival.Player.Board.Exists(p => p.Id == 1));
            Assert.Equal(castsRemoval ? 1.0 : life, caster.Life);
            Assert.Null(caster.Loss);
        });
    }

    /// <summary>Both instant-response paths consider the listeners surviving the target's death.</summary>
    [Theory]
    [InlineData(false, false, 2, false)]
    [InlineData(true, false, 2, false)]
    [InlineData(false, false, 3, true)]
    [InlineData(true, false, 3, true)]
    [InlineData(false, true, 1, true)]
    [InlineData(true, true, 1, true)]
    public void TryInstantRemoval_TwoListeners_BudgetsOnlyActualDeath(bool stack, bool exile, int life, bool cast)
    {
        var answer = Read("Response", "Instant", exile ? "Exile target creature." : "Destroy target creature.", "{B}", 1);
        Run(stack, answer, life, (caster, rival) =>
        {
            var victim = Assert.Single(rival.Player.Board);
            var listener = Read("Survivor", "Creature", Drain, "{1}", 1, 1, 1);
            rival.Player.Board.Add(new GoldfishPlayer.Permanent(listener, -1, -1, false, false, 1));
            Assert.Equal(cast, TableGame.TryInstantRemoval(caster, rival, victim));
            Assert.Equal(!cast, caster.Player.Hand.Contains(1));
            Assert.Equal(!cast, rival.Player.Board.Contains(victim));
            Assert.Equal(cast && !exile ? 1.0 : life, caster.Life);
            Assert.Null(caster.Loss);
            if (!cast)
            {
                Assert.DoesNotContain(caster.Player.Board, land => land.Tapped);
            }
        });
    }

    /// <summary>Protection that already resolved prevents a drain, so it cannot consume the budget.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryInstantRemoval_ProtectedLife_CanDestroyAtOneLife(bool stack)
    {
        Run(stack, Read("Answer", "Instant", "Destroy target creature.", "{B}", 1), 1, (caster, rival) =>
        {
            caster.ProtectedUntilUntap = true;
            Assert.True(TableGame.TryInstantRemoval(caster, rival, Assert.Single(rival.Player.Board)));
            Assert.Equal(1.0, caster.Life);
            Assert.Null(caster.Loss);
        });
    }

    /// <summary>An estimate is not a guaranteed death trigger payment.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeathLoss_ApproximateDeathDrain_OnlyCountsFixedListener(bool stack)
    {
        var answer = Read("Answer", "Instant", "Destroy target creature.", "{B}", 1);
        Run(stack, answer, 2, (caster, rival) =>
        {
            var victim = Assert.Single(rival.Player.Board);
            var estimate = Creature("Estimate", 1, new Effect(EffectKind.OpponentLifeLoss, Trigger.CreatureDies, 1)
            {
                Approximation = new(1, null, 0, 1, null, null),
            });
            rival.Player.Board.Add(new GoldfishPlayer.Permanent(estimate, -1, -1, false, false, 1));
            var target = new TableRemoval.Target(rival, victim, answer.TableInteraction, caster);
            Assert.Equal(1, target.DeathLoss());
            Assert.Equal(2.0, caster.Life);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Find_OnlyLegalOpponentForDeathDrain_SelectsSaferCreature(bool stack)
    {
        var removal = Read("Answer", "Instant", "Destroy target creature.", "{B}", 1);
        Run(stack, removal, 1, (caster, rival) =>
        {
            rival.Player.Board.Clear();
            var threat = Creature("Large threat", 8, new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.SelfDies, 1));
            var dangerous = new GoldfishPlayer.Permanent(threat, -1, 0, false, false, 8);
            var safe = new GoldfishPlayer.Permanent(Creature("Small body", 1), -1, 0, false, false, 1);
            rival.Player.Board.AddRange([dangerous, safe]);
            Assert.Same(dangerous, caster.FindRemoval(removal).Permanent);
            caster.Game.Seats[1].ProtectedUntilUntap = true;
            caster.Game.Seats[3].ProtectedUntilUntap = true;

            Assert.Same(safe, caster.FindRemoval(removal).Permanent);
        });
    }

    private static GoldfishCard Read(string name, string type, string text, string cost, int value, int? power = null, int? toughness = null)
    {
        var source = Card(name, type, text, cost, value) with { Power = power?.ToString(), Toughness = toughness?.ToString() };
        var (_, cards) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], GoldfishCardRules.Default);
        return Assert.Single(cards);
    }

    private static void Run(bool stack, GoldfishCard removal, int life, Action<TableGame.Seat, TableGame.Seat> verify)
    {
        var bears = Read("Grizzly Bears", "Creature — Bear", "", "{1}{G}", 2, 2, 2);
        var divination = Read("Divination", "Sorcery", "Draw two cards.", "{2}{U}", 3);
        var cutthroat = Read("Zulaport Cutthroat", "Creature — Human Rogue Ally", Drain, "{1}{B}", 2, 1, 1);
        GoldfishCard[] lands =
        [
            Land with { LandMana = new Mana(ManaColor.Black, 1) },
            Land with { LandMana = new Mana(ManaColor.Red, 1) },
            Land with { LandMana = new Mana(ManaColor.Green, 1) },
            Land with { LandMana = new Mana(ManaColor.Blue, 1) },
        ];
        var decks = Create();
        decks[2] = Deck([Blank], [removal, bears, divination, .. lands, .. lands, .. lands]);
        decks[0] = Deck([Blank], [cutthroat]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool verified = false;
        game.Run(default, caster =>
        {
            if (game.Turn != 1 || verified)
            {
                return;
            }

            verified = true;
            var player = caster.Player;
            player.Hand.Clear();
            player.Hand.AddRange([1, 2, 3]);
            for (int id = 4; id <= 15; id++)
            {
                int index = player.Library.IndexOf(id);
                if (index >= 0)
                {
                    player.SetAside(index);
                }
                player.EnterLand(id);
            }

            var rival = game.Seats[0];
            rival.Player.Hand.Remove(1);
            rival.Player.Resolve(1);
            caster.Life = life;
            verify(caster, rival);
        });
        Assert.True(verified);
        Assert.Null(pilot?.StopReason);
    }
}
