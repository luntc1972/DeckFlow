using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class TableCastingSequenceTests
{
    private static readonly GoldfishCard Swamp = Land with
    {
        Name = "Swamp",
        LandMana = new Mana(ManaColor.Black, 1),
        LandTypes = ManaColor.Black,
    };
    private static readonly GoldfishCard Ritual = Read("Dark Ritual", "Instant", "Add {B}{B}{B}.", "{B}", 1);
    private static readonly GoldfishCard Culling = Read("Culling the Weak", "Instant",
        "As an additional cost to cast this spell, sacrifice a creature.\nAdd {B}{B}{B}{B}.", "{B}", 1);
    private static readonly GoldfishCard Eidolon = Read("Eidolon of Rhetoric", "Enchantment Creature — Spirit",
        "Each player can't cast more than one spell each turn.", "{2}{W}", 3);
    private static readonly GoldfishCard Silence = Read("Deafening Silence", "Enchantment",
        "Each player can't cast more than one noncreature spell each turn.", "{W}", 1);
    private static readonly GoldfishCard Canonist = Read("Ethersworn Canonist", "Artifact Creature — Human Cleric",
        "Each player who has cast a nonartifact spell this turn can't cast additional nonartifact spells.", "{1}{W}", 2);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void CastNext_RivalLimit_PreservesRitualManaAndVictim(bool stack, bool sacrifice)
    {
        var payoff = sacrifice ? Body(4) : Read("Draw spell", "Sorcery", "Draw two cards.", "{2}{B}", 3);
        Run(stack, [payoff, Swamp, sacrifice ? Culling : Ritual, Body(1)], 1, Eidolon, caster =>
        {
            var player = caster.Player;
            player.Resolve(4);
            player.Hand.Add(3);
            player.Policy.CastNext();

            Assert.Equal(0, player.SpellsCastThisTurn);
            Assert.Equal(new[] { 1, 3 }, player.Hand.ToArray());
            Assert.Contains(player.Board, p => p.Id == 4 && !p.Removed);
            Assert.False(Assert.Single(player.Board, p => p.Id == 2).Tapped);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void CastNext_NonartifactLimit_ExemptsArtifactPayoff(bool stack, bool artifact)
    {
        var payoff = Body(3) with { Types = artifact ? CardType.Artifact | CardType.Creature : CardType.Creature };
        Run(stack, [payoff, Swamp, Ritual], 1, Canonist, caster =>
        {
            var player = caster.Player;
            player.Hand.Add(3);
            player.Policy.CastNext();

            Assert.Equal(artifact ? 2 : 0, player.SpellsCastThisTurn);
            Assert.Equal(artifact, Assert.Single(player.Board, p => p.Id == 2).Tapped);
            Assert.Equal(artifact ? 0 : 2, player.Hand.Count);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_NoncreatureLimit_SkipsWeakerFirstRitual(bool stack)
    {
        var cabal = Read("Cabal Ritual", "Instant",
            "Add {B}{B}{B}.\nThreshold — Add {B}{B}{B}{B}{B} instead if seven or more cards are in your graveyard.",
            "{1}{B}", 2);
        Run(stack, [Body(4), Swamp, Swamp, Ritual, cabal], 2, Silence, caster =>
        {
            var player = caster.Player;
            player.Hand.AddRange([5, 4]);
            player.Policy.CastNext();

            Assert.Equal(2, player.SpellsCastThisTurn);
            Assert.Equal(5, Assert.Single(player.Hand));
            Assert.Contains(player.Board, p => p.Id == 1 && !p.Removed);
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void CastNext_SacrificingOwnLimit_RequiresSacrificeBeforeSecondRitual(bool stack, bool canonist)
    {
        Run(stack, [Body(6), Swamp, Ritual, Culling, canonist ? Canonist : Eidolon], 1, null, caster =>
        {
            var player = caster.Player;
            player.Resolve(5);
            player.Hand.AddRange([3, 4]);
            player.Policy.CastNext();

            Assert.Equal(3, player.SpellsCastThisTurn);
            Assert.Empty(player.Hand);
            Assert.DoesNotContain(player.Board, p => p.Id == 5 && !p.Removed);
            Assert.Contains(player.Board, p => p.Id == 1 && !p.Removed);
        });
    }

    [Theory]
    [InlineData(false, "direct")]
    [InlineData(true, "direct")]
    [InlineData(false, "discard")]
    [InlineData(true, "discard")]
    [InlineData(false, "ritual")]
    [InlineData(true, "ritual")]
    [InlineData(false, "noncreature")]
    [InlineData(true, "noncreature")]
    public void CheckCombo_BlockedSequence_DoesNotSpendOrRecordAnAttempt(bool stack, string route)
    {
        var first = Piece("First");
        var second = Piece("Second", route == "ritual" ? 3 : 1);
        var outlet = Read("Skirge Familiar", "Creature", "Flying\nDiscard a card: Add {B}.", "{4}{B}", 5);
        GoldfishCard[] cards = route switch
        {
            "discard" => [first, Swamp, second, outlet, Blank],
            "ritual" => [second, Swamp, Ritual, first],
            _ => [first, Swamp, Swamp, second],
        };
        int lands = route is "discard" or "ritual" ? 1 : 2;
        Run(stack, cards, lands, route == "noncreature" ? Silence : Eidolon, caster =>
        {
            var player = caster.Player;
            if (lands == 1)
            {
                player.Resolve(4);
            }
            player.Hand.Add(lands + 2);
            if (route == "discard")
            {
                player.Hand.Add(5);
            }
            var hand = player.Hand.ToArray();
            player.Policy.CheckCombo();

            Assert.Null(caster.FirstCatalogComboAttemptTurn);
            Assert.False(caster.Game.Finished);
            Assert.Equal(0, player.SpellsCastThisTurn);
            Assert.Equal(hand, player.Hand.ToArray());
            Assert.Equal(lands, player.Mana.Available);
            Assert.All(player.Board, p => Assert.False(p.Tapped));
        }, new GoldfishCombo([first.Name, second.Name]));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    public void CheckCombo_ExemptOrRemovedLimit_AllowsBothPieces(bool stack, int landsWhenSacrificing)
    {
        var first = Piece("First");
        var second = landsWhenSacrificing == 0 ? Body(1) : Piece("Second");
        int lands = landsWhenSacrificing == 1 ? 1 : 2;
        GoldfishCard[] cards = lands == 1
            ? [first, Swamp, second, Culling, Eidolon]
            : [first, Swamp, Swamp, second, Culling, Eidolon];
        Run(stack, cards, lands, landsWhenSacrificing == 0 ? Silence : null, caster =>
        {
            var player = caster.Player;
            player.Hand.Add(lands + 2);
            if (landsWhenSacrificing != 0)
            {
                player.Resolve(lands + 4);
                player.Hand.Add(lands + 3);
                player.Policy.CheckCombo();
                Assert.Null(caster.FirstCatalogComboAttemptTurn);
                Assert.Equal(1, player.SpellsCastThisTurn);
            }

            player.Policy.CheckCombo();

            Assert.NotNull(caster.FirstCatalogComboAttemptTurn);
            Assert.Same(caster, caster.Game.Winner);
            Assert.Equal(TableLossCause.Combo, caster.Game.WinCause);
            Assert.Equal(landsWhenSacrificing == 0 ? 2 : 3, player.SpellsCastThisTurn);
        }, new GoldfishCombo([first.Name, second.Name]));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void CheckCombo_LimitOnOnePiece_ResolvesThatPieceLast(bool stack, bool limitFirst)
    {
        var limit = Eidolon with { CastingCost = new Cost { Generic = 1 } };
        var other = Piece("Other piece");
        var first = limitFirst ? limit : other;
        var second = limitFirst ? other : limit;
        Run(stack, [first, Swamp, Swamp, second], 2, null, caster =>
        {
            caster.Player.Hand.Add(4);
            caster.Player.Policy.CheckCombo();

            Assert.NotNull(caster.FirstCatalogComboAttemptTurn);
            Assert.Equal(2, caster.Player.SpellsCastThisTurn);
            Assert.Same(caster, caster.Game.Winner);
        }, new GoldfishCombo([first.Name, second.Name]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CheckCombo_OnlySacrificeWouldBreakCombo_PreservesManaAndAllPieces(bool stack)
    {
        var first = Piece("First");
        var second = Piece("Second");
        Run(stack, [first, Swamp, second, Culling, Eidolon], 1, null, caster =>
        {
            var player = caster.Player;
            player.Hand.AddRange([3, 4]);
            player.Resolve(5);
            player.Policy.CheckCombo();
            Assert.Null(caster.FirstCatalogComboAttemptTurn);
            Assert.Equal(0, player.SpellsCastThisTurn);
            Assert.Equal(new[] { 1, 3, 4 }, player.Hand.ToArray());
            Assert.Contains(player.Board, p => p.Id == 5);
            Assert.All(player.Board, p => Assert.False(p.Tapped));
        }, new GoldfishCombo([first.Name, second.Name, Eidolon.Name]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CheckCombo_SacrificeRemovesLimit_ReordersPendingLimitAfterOtherPiece(bool stack)
    {
        var limit = Silence with { CastingCost = new Cost { Generic = 1 } };
        var other = Piece("Second");
        Run(stack, [limit, Swamp, other, Culling, Eidolon], 1, null, caster =>
        {
            var player = caster.Player;
            player.Hand.AddRange([3, 4]);
            player.Resolve(5);
            player.Policy.CheckCombo();
            Assert.Equal(1, player.SpellsCastThisTurn);
            Assert.Null(caster.FirstCatalogComboAttemptTurn);
            player.Policy.CheckCombo();
            Assert.Same(caster, caster.Game.Winner);
        }, new GoldfishCombo([limit.Name, other.Name]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckCombo_RequiredCreatureAndExpendableCommander_SacrificesCommander(bool stack)
    {
        var one = Piece("First");
        var two = Piece("Second");
        var third = Body(2);
        Run(stack, [one, Swamp, two, Culling, third], 1, null, caster =>
        {
            var player = caster.Player;
            player.Hand.AddRange([3, 4]);
            player.Resolve(5);
            player.Resolve(0);
            player.Policy.CheckCombo();
            Assert.Equal(1, player.SpellsCastThisTurn);
            Assert.DoesNotContain(player.Board, p => p.Id == 0);
            Assert.Contains(player.Board, p => p.Id == 5);
            player.Policy.CheckCombo();
            Assert.Same(caster, caster.Game.Winner);
        }, new GoldfishCombo([one.Name, two.Name, third.Name]));
    }

    private static void Run(bool stack, GoldfishCard[] cards, int lands, GoldfishCard? restriction,
        Action<TableGame.Seat> verify, params GoldfishCombo[] combos)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], restriction is null ? [] : [restriction]);
        decks[2] = Deck([TableTestDecks.Creature("Leader", 1) with { CastingCost = new Cost { IsPayable = false } }], cards, combos);
        var game = new TableGame(decks, 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true },
            stackPilot: stack ? new GoldfishStackPilot { UseCardModels = true } : null);
        bool verified = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            if (restriction is not null)
            {
                game.Seats[0].Player.Resolve(1);
            }
            seat.Player.Hand.Clear();
            seat.Player.Hand.Add(1);
            for (int i = 2; i < lands + 2; i++)
            {
                seat.Player.EnterLand(i);
            }
            verify(seat);
            verified = true;
        });
        Assert.True(verified);
    }

    private static GoldfishCard Body(int cost) => TableTestDecks.Creature("Body", cost) with
    {
        CastingCost = new Cost { Generic = cost },
        ManaValue = cost,
        Toughness = cost,
    };

    private static GoldfishCard Piece(string name, int cost = 1) =>
        Spell(name, cost) with { IsPermanent = true, Types = CardType.Artifact };

    private static GoldfishCard Read(string name, string type, string oracle, string cost, int value) =>
        GoldfishCardProfilerTests.Profile(GoldfishCardProfilerTests.Card(name, type, oracle, cost, value))
            .Library.Single(card => card.Name == name);
}
