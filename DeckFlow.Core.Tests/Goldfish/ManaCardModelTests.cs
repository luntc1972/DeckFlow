using System.Reflection;
using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks life, permanent and graveyard dependencies of the four decks' mana sources.</summary>
public sealed class ManaCardModelTests
{
    /// <summary>Forecasting is side-effect free. Only a colored payment costs life.</summary>
    [Theory]
    [InlineData("Talisman of Creativity", ManaColor.Red)]
    [InlineData("Talisman of Progress", ManaColor.Blue)]
    [InlineData("Talisman of Hierarchy", ManaColor.Black)]
    public void Pay_Talisman_ChargesOnlyCommittedColoredPayments(string name, ManaColor color)
    {
        Play([Blank with { Name = name, IsPermanent = true, Types = CardType.Artifact,
            PermanentMana = new Mana(color | ManaColor.Colorless, 1) }], seat =>
        {
            var player = seat.Player;
            player.Resolve(1);
            var cost = new Cost { Symbols = [new Symbol(color)] };
            Assert.True(player.Mana.Pay(cost, spend: false));
            Assert.Equal(40, seat.Life);
            Assert.True(player.Mana.Pay(new Cost { Generic = 1 }));
            Assert.Equal(40, seat.Life);
            player.Board[0].Tapped = false;
            Assert.True(player.Mana.Pay(cost));
            Assert.Equal(39, seat.Life);
        });
    }

    /// <summary>Spending one counter retains the other counter on the artifact.</summary>
    [Fact]
    public void Pay_PentadPrism_SpendsCountersIndividually()
    {
        Play([Blank with { Name = "Pentad Prism", IsPermanent = true, Types = CardType.Artifact }], seat =>
        {
            var player = seat.Player;
            player.Resolve(1);
            player.Board[0].Charge = 2;
            Assert.True(player.Mana.Pay(new Cost { Generic = 1 }));
            Assert.Equal(1, player.Board[0].Charge);
            Assert.False(player.Board[0].Tapped);
            Assert.True(player.Mana.Pay(new Cost { Generic = 1 }));
            Assert.False(player.Mana.Pay(new Cost { Generic = 1 }));
        });
    }

    /// <summary>A creature is required and sacrificed on cast, before resolving the mana effect.</summary>
    [Fact]
    public void Cast_CullingTheWeak_PaysCreatureCostBeforeMana()
    {
        Play([Spell("Culling the Weak", 0), Creature("Victim", 1)], seat =>
        {
            var player = seat.Player;
            Assert.False(player.Cast(1));
            player.Hand.Remove(2);
            player.Resolve(2);
            Assert.True(player.Cast(1));
            Assert.Empty(player.Board);
            Assert.Equal(4, player.Mana.Available);
        });
    }

    /// <summary>The Drum can tap a creature before it loses summoning sickness.</summary>
    [Fact]
    public void Pay_DrumAndFreshCreature_TapsBothForOneMana()
    {
        Play([Blank with { Name = "Springleaf Drum", IsPermanent = true, Types = CardType.Artifact },
            Creature("Fresh", 1)], seat =>
        {
            var player = seat.Player;
            player.Resolve(1);
            Assert.Equal(0, player.Mana.Available);
            player.Resolve(2);
            Assert.True(player.Mana.Pay(new Cost { Symbols = [new Symbol(ManaColor.Blue)] }));
            Assert.All(player.Board, p => Assert.True(p.Tapped));
            Assert.Equal(0, player.Mana.Available);
        });
    }

    /// <summary>Threshold counts any card while Songs counts only creature cards.</summary>
    [Fact]
    public void Cast_RitualsWithSevenCardsInGraveyard_UseDifferentCounts()
    {
        Play([Spell("Cabal Ritual", 0), Spell("Songs of the Damned", 0), Creature("Creature", 1)], seat =>
        {
            var player = seat.Player;
            player.DiscardCard(3);
            player.MillFromTop(6);
            Assert.True(player.Cast(1));
            Assert.Equal(5, player.Mana.Available);
            Assert.True(player.Cast(2));
            Assert.Equal(6, player.Mana.Available);
        });
    }

    /// <summary>Rain does not sacrifice lands until the extra black mana is spent.</summary>
    [Fact]
    public void Pay_RainOfFilth_SacrificesTappedLandOnCommitOnly()
    {
        Play([Spell("Rain of Filth", 0), Land], seat =>
        {
            var player = seat.Player;
            player.Hand.Remove(2);
            player.EnterLand(2, forceTapped: true);
            Assert.True(player.Cast(1));
            var cost = new Cost { Symbols = [new Symbol(ManaColor.Black)] };
            Assert.True(player.Mana.Pay(cost, spend: false));
            Assert.Single(player.Board);
            Assert.True(player.Mana.Pay(cost));
            Assert.Empty(player.Board);
            Assert.Equal(0, player.Mana.Available);
        });
    }

    /// <summary>Rain cannot use the Talisman's black mana when its damage would be lethal.</summary>
    [Theory]
    [InlineData(0.56)]
    [InlineData(1.0)]
    public void PlanRituals_RejectsRainOfFilthAtOneLifeOrLess(double life)
    {
        var player = RainOfFilthGame(life).Player!;

        Assert.Null(player.Mana.PlanRituals(player.Card(2).CastingCost));
    }

    /// <summary>Rain can fund Tendrils when the pilot can survive the Talisman's damage.</summary>
    [Fact]
    public void PlanRituals_SelectsRainOfFilthAtTwoLife()
    {
        var player = RainOfFilthGame(2).Player!;

        Assert.Equal(new[] { 1 }, player.Mana.PlanRituals(player.Card(2).CastingCost));
    }

    /// <summary>The ritual's Talisman damage and the target's life loss share one life budget.</summary>
    [Fact]
    public void PlanRituals_RejectsCombinedTalismanAndTargetLifeCost()
    {
        var player = RainOfFilthGame(2).Player!;

        Assert.Null(player.Mana.PlanRituals(player.Card(2).CastingCost, effectLife: 1));
    }

    /// <summary>A failed ritual payment leaves the solo game state unchanged and reports no progress.</summary>
    [Fact]
    public void CastNext_SoloDoesNotReportProgressWhenRainOfFilthCannotBePaid()
    {
        var game = RainOfFilthGame(0.56);
        var player = game.Player!;
        var hand = player.Hand.ToArray();
        var board = player.Board.Select(permanent => (permanent.Id, permanent.Tapped)).ToArray();
        double life = game.Life;

        GoldfishCastResult result = player.Policy.CastNext();

        Assert.Equal(hand, player.Hand.ToArray());
        Assert.Equal(board, player.Board.Select(permanent => (permanent.Id, permanent.Tapped)).ToArray());
        Assert.Equal(life, game.Life);
        Assert.NotEqual(GoldfishCastResult.Progress, result);
    }

    /// <summary>One Treasure and two colorless payments fund the ritual without spending life.</summary>
    [Fact]
    public void CastRituals_DamagingRedWouldBeLethal_UsesTreasureAndSafeColorlessModes()
    {
        var game = SeethingSongGame(withCombo: false, safeMana: true);
        var player = game.Player!;
        var target = player.Card(2).CastingCost;
        Assert.Equal(5, player.Mana.Available);
        var plan = player.Mana.PlanRituals(target);
        Assert.Equal(new[] { 1 }, plan);
        Assert.Equal(2, player.Mana.Treasure);
        Assert.True(player.Mana.CastRituals(plan!));
        Assert.Equal(0.56, game.Life);
        Assert.Equal(7, player.Mana.Available);
        Assert.Equal(1, player.Mana.Treasure);
        Assert.All(player.Board.Where(piece => piece.Id is 8 or 9), piece => Assert.True(piece.Tapped));
        Assert.True(player.Mana.Pay(target));
        Assert.Equal(1, player.Mana.Available);
        Assert.Equal(0.56, game.Life);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CastNext_SeethingSongHasSafePayment_CastsPayoffWithoutLifeLoss(bool withCombo)
    {
        var game = SeethingSongGame(withCombo, safeMana: true);
        var player = game.Player!;
        for (int attempt = 0; attempt < 4 && player.Hand.Contains(2); attempt++)
        {
            player.Policy.CastNext();
        }

        Assert.DoesNotContain(1, player.Hand);
        Assert.DoesNotContain(2, player.Hand);
        Assert.Equal(0.56, game.Life);
        Assert.Contains(player.Board, piece => piece.Id == 2);
    }

    /// <summary>A refused Seething Song payment leaves normal solo casting with no progress.</summary>
    [Fact]
    public void CastNext_SoloDoesNotReportProgressWhenSeethingSongCannotBePaid()
    {
        AssertFailedSeethingSongDoesNotReportProgress(SeethingSongGame(withCombo: false));
    }

    /// <summary>A refused Seething Song payment leaves a solo combo attempt with no progress.</summary>
    [Fact]
    public void CastNext_SoloDoesNotReportProgressWhenComboRitualCannotBePaid()
    {
        var game = SeethingSongGame(withCombo: true);
        var player = game.Player!;
        Assert.Null(player.Mana.PlanRituals(player.Card(2).CastingCost));
        var board = player.Board.Select(permanent => (Permanent: permanent, permanent.Tapped)).ToArray();
        int treasures = player.Mana.Treasure;
        double life = game.Life;

        var result = GoldfishCastResult.Progress;
        for (int attempt = 0; attempt < 10 && result == GoldfishCastResult.Progress; attempt++)
        {
            result = player.Policy.CastNext();
        }

        Assert.NotEqual(GoldfishCastResult.Progress, result);
        Assert.Contains(1, player.Hand);
        Assert.Contains(2, player.Hand);
        Assert.Equal(treasures, player.Mana.Treasure);
        Assert.Equal(life, game.Life);
        foreach (var (permanent, tapped) in board)
        {
            Assert.Contains(permanent, player.Board);
            Assert.Equal(tapped, permanent.Tapped);
        }
    }

    /// <summary>The solo casting loop still plays a free creature after payment invalidates Diabolic Intent.</summary>
    [Fact]
    public void CastNext_SoloContinuesWhenPaymentSacrificesDiabolicIntentsOnlyCreature()
    {
        var intent = Spell("Diabolic Intent", 2) with
        {
            Types = CardType.Sorcery,
            CastingCost = new Cost { Generic = 1, Symbols = [new Symbol(ManaColor.Black)] },
            Search = new Tutor(CardType.None, null, Destination.Hand),
        };
        var freeCreature = Spell("Free Creature", 0) with
        {
            IsPermanent = true,
            IsCreature = true,
            Types = CardType.Creature,
        };
        var manaCreature = freeCreature with
        {
            Name = "Mana Creature",
            HasHaste = true,
            SacrificeMana = new Mana(ManaColor.Black, 2),
        };
        GoldfishGame game = new(Deck([Blank], [intent, freeCreature, manaCreature]), null, 1, 0, null)
        {
            Life = 40,
        };
        var player = game.Player!;
        player.Hand.AddRange([1, 2]);
        player.Resolve(3);

        var result = GoldfishCastResult.Progress;
        for (int attempt = 0; attempt < 10 && result == GoldfishCastResult.Progress; attempt++)
        {
            result = player.Policy.CastNext();
        }

        Assert.NotEqual(GoldfishCastResult.Progress, result);
        Assert.DoesNotContain(player.Board, permanent => permanent.Id == 3);
        Assert.Contains(player.Board, permanent => permanent.Id == 2);
    }

    /// <summary>Pay with the Swamp, sacrifice Blood Pet, then cast the creature without spending Dark Ritual.</summary>
    [Fact]
    public void CastNext_SoloCullingUsesSwamp_KeepsDarkRitual()
    {
        var player = CullingTheWeakGame(withCombo: false).Player!;

        var result = player.Policy.CastNext();
        Assert.Equal(GoldfishCastResult.Progress, result);
        Assert.DoesNotContain(player.Board, permanent => permanent.Id == 4);
        Assert.True(Assert.Single(player.Board, permanent => permanent.Id == 5).Tapped);
        Assert.Equal(2, Assert.Single(player.Hand));
        for (int attempt = 1; attempt < 10 && result == GoldfishCastResult.Progress; attempt++)
        {
            result = player.Policy.CastNext();
        }

        Assert.NotEqual(GoldfishCastResult.Progress, result);
        Assert.Contains(player.Board, permanent => permanent.Id == 3);
    }

    /// <summary>A solo combo can reserve Blood Pet for Culling and use the Swamp for its mana cost.</summary>
    [Fact]
    public void CastNext_ComboCullingUsesSwamp_KeepsDarkRitual()
    {
        var game = CullingTheWeakGame(withCombo: true);
        var player = game.Player!;

        var result = player.Policy.CastNext();
        Assert.Equal(GoldfishCastResult.Progress, result);
        Assert.DoesNotContain(player.Board, permanent => permanent.Id == 4);
        Assert.True(Assert.Single(player.Board, permanent => permanent.Id == 5).Tapped);
        Assert.Equal(new[] { 2, 3 }, player.Hand);
        for (int attempt = 1; attempt < 10 && !game.Finished && result == GoldfishCastResult.Progress; attempt++)
        {
            result = player.Policy.CastNext();
        }

        Assert.Equal(GoldfishStatistics.Outcome.Combo, game.Result);
    }

    /// <summary>A combo enabled by combat damage wins before a convoke spell can spend creature mana.</summary>
    [Fact]
    public void PlayOwnTurn_PostcombatComboWinLeavesManaSourceUntapped()
    {
        var legend = Creature("Legendary combo payoff", 1,
            new Effect(EffectKind.LegendaryCreatureMana, Trigger.Continuous, 1),
            new Effect(EffectKind.Charge, Trigger.CombatDamage, 1),
            new Effect(EffectKind.OpponentLifeLoss, Trigger.OtherCreatureDies, 1) { MinimumCharge = 1 }) with
        {
            IsLegendary = true,
            HasHaste = true,
            HasVigilance = true,
        };
        var piece = Creature("Combo piece", 1);
        var convoke = Creature("Convoke spell", 1) with
        {
            CastingCost = new Cost { Symbols = [new Symbol(ManaColor.Black)] },
            HasConvoke = true,
        };
        var combo = new GoldfishCombo([legend.Name, piece.Name], GoldfishComboResult.CreatureDies);
        var game = new GoldfishGame(Deck([legend], [piece, convoke], combo), null, 1, 0, null)
        {
            Life = 40,
        };
        typeof(GoldfishGame).GetProperty(nameof(GoldfishGame.Turn), BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(game, 1);
        var player = game.Player!;
        player.Resolve(0);
        player.Resolve(1);
        player.Hand.Add(2);
        var source = player.Board.Single(permanent => permanent.Id == 0);

        player.PlayOwnTurn();

        Assert.Equal(GoldfishStatistics.Outcome.Combo, game.Result);
        Assert.Contains(2, player.Hand);
        Assert.Contains(source, player.Board);
        Assert.False(source.Tapped);
    }

    private static GoldfishGame CullingTheWeakGame(bool withCombo)
    {
        var culling = Spell("Culling the Weak", 1) with
        {
            Types = CardType.Instant,
            CastingCost = new Cost { Symbols = [new Symbol(ManaColor.Black)] },
            RitualMana = new Mana(ManaColor.Black, 4),
        };
        var darkRitual = Spell("Dark Ritual", 1) with
        {
            Types = CardType.Instant,
            CastingCost = culling.CastingCost,
            RitualMana = new Mana(ManaColor.Black, 3),
        };
        var target = (withCombo ? Spell("Combo instant", 3) : Creature("Three Mana Creature", 2)) with
        {
            Types = withCombo ? CardType.Instant : CardType.Creature,
            CastingCost = new Cost { Symbols = [new Symbol(ManaColor.Black), new Symbol(ManaColor.Black), new Symbol(ManaColor.Black)] },
            ManaValue = 3,
        };
        var manaCreature = Creature("Blood Pet", 1) with
        {
            HasHaste = true,
            SacrificeMana = new Mana(ManaColor.Black, 1),
        };
        var swamp = Land with
        {
            Name = "Swamp",
            LandMana = new Mana(ManaColor.Black, 1),
            LandTypes = ManaColor.Black,
        };
        var comboPiece = Spell("Permanent combo piece", 0) with
        {
            IsPermanent = true,
            Types = CardType.Artifact,
        };
        GoldfishGame game = new(Deck([Blank], [culling, darkRitual, target, manaCreature, swamp, comboPiece],
            withCombo ? [new GoldfishCombo([target.Name, comboPiece.Name])] : []), null, 1, 0, null)
        {
            Life = 40,
        };
        if (withCombo)
        {
            typeof(GoldfishGame).GetProperty(nameof(GoldfishGame.Turn), BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(game, 1);
        }

        var player = game.Player!;
        player.Hand.AddRange([1, 2, 3]);
        player.Resolve(4);
        player.EnterLand(5);

        if (withCombo)
        {
            player.Resolve(6);
        }

        return game;
    }

    private static void AssertFailedSeethingSongDoesNotReportProgress(GoldfishGame game)
    {
        var player = game.Player!;
        Assert.Null(player.Mana.PlanRituals(player.Card(2).CastingCost));
        var hand = player.Hand.ToArray();
        var board = player.Board.Select(permanent => (permanent.Id, permanent.Tapped)).ToArray();
        int treasures = player.Mana.Treasure;
        double life = game.Life;

        GoldfishCastResult result = player.Policy.CastNext();

        Assert.Equal(hand, player.Hand.ToArray());
        Assert.Equal(board, player.Board.Select(permanent => (permanent.Id, permanent.Tapped)).ToArray());
        Assert.Equal(treasures, player.Mana.Treasure);
        Assert.Equal(life, game.Life);
        Assert.NotEqual(GoldfishCastResult.Progress, result);
    }

    private static GoldfishGame SeethingSongGame(bool withCombo, bool safeMana = false)
    {
        var song = Spell("Seething Song", 3) with
        {
            Types = CardType.Instant,
            CastingCost = new Cost { Generic = 2, Symbols = [new Symbol(ManaColor.Red)] },
            RitualMana = new Mana(ManaColor.Red, 5),
        };
        var target = Spell("Blue Creature", 6) with
        {
            IsPermanent = true,
            IsCreature = true,
            Types = CardType.Creature,
            CastingCost = new Cost { Generic = 5, Symbols = [new Symbol(ManaColor.Blue)] },
        };
        var comboPiece = Spell("Combo Artifact", 0) with
        {
            IsPermanent = true,
            Types = CardType.Artifact,
        };
        var swamp = Land with
        {
            Name = "Swamp",
            LandMana = new Mana(ManaColor.Black, 1),
            LandTypes = ManaColor.Black,
        };
        var hierarchy = Spell("Talisman of Hierarchy", 2) with
        {
            IsPermanent = true,
            Types = CardType.Artifact,
            PermanentMana = new Mana(ManaColor.Colorless | ManaColor.White | ManaColor.Black, 1),
        };
        var creativity = hierarchy with
        {
            Name = "Talisman of Creativity",
            PermanentMana = new Mana(ManaColor.Colorless | ManaColor.Blue | ManaColor.Red, 1),
        };
        var tokenMana = Spell("Token Mana Creature", 1) with
        {
            IsPermanent = true,
            IsCreature = true,
            Types = CardType.Creature,
            Effects = [new Effect(EffectKind.GrantTokenMana, Trigger.Continuous, 1) { TokenTapColor = ManaColor.Green }],
        };
        var sacrificeMana = comboPiece with
        {
            Name = "Sacrifice Artifact",
            SacrificeMana = new Mana(safeMana ? GoldfishMana.AnyColor : ManaColor.Blue, 1),
        };
        GoldfishGame game = new(Deck([Blank],
            [song, target, comboPiece, swamp, swamp, swamp, swamp, hierarchy, creativity, tokenMana, sacrificeMana],
            withCombo ? [new GoldfishCombo([target.Name, comboPiece.Name])] : []), null, 1, 0, null)
        {
            Life = 0.56,
        };
        // Combo attempts start on turn one. Set the turn without untapping the scripted board.
        typeof(GoldfishGame).GetProperty(nameof(GoldfishGame.Turn), BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(game, 1);
        var player = game.Player!;
        player.Hand.AddRange(withCombo ? [1, 2, 3] : [1, 2]);
        for (int id = 4; id <= 7; id++)
        {
            player.EnterLand(id, forceTapped: true);
        }

        for (int id = 8; id <= 11; id++)
        {
            player.Resolve(id);
        }

        player.Mana.Treasure = safeMana ? 2 : 0;
        if (!safeMana)
        {
            // Three sources remain, but the only source of red would deal lethal damage.
            Assert.Equal(3, player.Mana.Available);
            Assert.False(player.Mana.Pay(song.CastingCost, spend: false));
        }
        return game;
    }

    [Fact]
    public void PlayOwnTurn_UnpayableTalismanRitual_CompletesWithoutRepeatingTheCast()
    {
        int decisions = 0;
        var chooser = new GoldfishRecorder(new Random(1), decision =>
        {
            Assert.True(++decisions <= 2, "The same refused ritual was repeatedly proposed.");
            return decision.DefaultId;
        });
        var game = RainOfFilthGame(1, chooser);
        var player = game.Player!;
        Assert.Equal(14, player.TopCard);

        player.PlayOwnTurn();

        Assert.Contains(14, player.Hand);
        Assert.Contains(1, player.Hand);
        Assert.Contains(2, player.Hand);
        Assert.Equal(1, game.Life);
        Assert.False(player.Board.Single(p => p.Id == 3).Tapped);
    }

    private static GoldfishGame RainOfFilthGame(double life, GoldfishChooser? chooser = null)
    {
        var rain = Spell("Rain of Filth", 1) with
        {
            Types = CardType.Instant,
            CastingCost = new Cost { Symbols = [new Symbol(ManaColor.Black)] },
        };
        var tendrils = Spell("Tendrils of Agony", 4) with
        {
            Types = CardType.Sorcery,
            CastingCost = new Cost
            {
                Generic = 2,
                Symbols = [new Symbol(ManaColor.Black), new Symbol(ManaColor.Black)],
            },
            Effects = [new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.Resolution, 2)],
        };
        var talisman = Spell("Talisman of Hierarchy", 2) with
        {
            IsPermanent = true,
            Types = CardType.Artifact,
            PermanentMana = new Mana(ManaColor.Colorless | ManaColor.White | ManaColor.Black, 1),
        };
        GoldfishGame game = new(Deck([Blank], [rain, tendrils, talisman, .. Enumerable.Repeat(Land, 10)]), null, 1, 0, null,
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, chooser: chooser)
        {
            Life = life,
        };
        var player = game.Player!;
        player.Open();
        player.Draw(13 - PodRules.HandSize, opening: true);
        player.Hand.Clear();
        player.Hand.AddRange([1, 2]);
        player.Resolve(3);
        for (int id = 4; id < 14; id++)
        {
            player.EnterLand(id, forceTapped: true);
        }

        return game;
    }

    /// <summary>Runs a single scripted main phase with deterministic card ids.</summary>
    private static void Play(GoldfishCard[] opening, Action<TableGame.Seat> check)
    {
        var decks = Create();
        decks[2] = Deck([Blank], opening);
        TableGame game = new(decks, 7, 0, [2, 0, 3, 1], new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                check(seat);
            }
        });
    }
}
