using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishSoloStackTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_SyntheticCounter_OnlyRealSpellsPublishCastEvents(bool defend)
    {
        var listener = Spell("Cast observer", 0) with
        {
            Effects = [new Effect(EffectKind.LifeGain, Trigger.SpellCast, 1)],
        };
        var payoff = Spell("Payoff", 7) with
        {
            Types = CardType.Sorcery,
            Effects = [new Effect(EffectKind.LifeGain, Trigger.Resolution, 5)],
        };
        var protection = Counter("Protection", "Counter target spell.");
        var script = new GoldfishScript
        {
            KeepDeckOrder = true,
            KeepOpeningHand = true,
            RivalAnswers = [[GoldfishRival.Answer.Counterspell, GoldfishRival.Answer.Counterspell], [], []],
            RivalRoll = _ => 0,
        };
        var stats = new GoldfishStatistics();
        var game = new GoldfishGame(Deck([Blank], [listener, payoff, defend ? protection : Blank]),
            PodProfile.ForBracket(3), 1, 0, stats, script, useStack: true);
        var player = game.Player!;
        player.Open();
        Assert.True(player.Hand.Remove(1));
        player.Board.Add(new GoldfishPlayer.Permanent(listener, 1, -1, false, false, 0));

        Assert.Equal(defend, player.Cast(2, free: true));
        Assert.Equal(defend ? 2 : 1, player.SpellsCastThisTurn);
        Assert.Equal(defend ? 0 : 1, stats.Counters);
        Assert.Equal(defend ? 47 : 41, game.Life);
        Assert.Equal(1, game.SyntheticCounterAttempts);
        Assert.DoesNotContain(2, player.Hand);
        Assert.True(game.Rivals[0].Use(GoldfishRival.Answer.Counterspell, 1));
    }

    [Theory]
    [InlineData("Permission", "Counter target spell.", true)]
    [InlineData("Veto", "Counter target noncreature spell.", true)]
    [InlineData("Instant", "Counter target instant spell.", true)]
    [InlineData("Bilbo's Gambit", "Return target spell to its owner's hand.", true)]
    [InlineData("Summons", "Counter target creature spell.", false)]
    [InlineData("Limit", "Counter target spell with mana value 2 or less.", false)]
    [InlineData("Reverse the Polarity", "Choose one —\n• Counter all other spells.", false)]
    [InlineData("No reading", "", false)]
    [InlineData("Unknown", "Counter target spell if it is red.", false)]
    public void Cast_SyntheticCounter_RequiresKnownLegalDefense(string name, string text, bool defend)
    {
        var game = CounterGame(true, Counter(name, text));
        var player = game.Player!;
        Assert.Equal(defend, player.Cast(1, free: true));
        Assert.Equal(!defend, player.Hand.Contains(2));
        Assert.Equal(defend ? 2 : 1, player.SpellsCastThisTurn);
        Assert.Equal(1, game.SyntheticCounterAttempts);
        Assert.Equal(defend ? 39 : 40, game.Life);
    }

    [Fact]
    public void Cast_SyntheticCounter_SkipsIllegalFirstOptionAndUsesLegalAnswer()
    {
        var game = CounterGame(true, Counter("First", "Counter target creature spell."),
            Counter("Second", "Counter target spell."));
        var player = game.Player!;
        Assert.True(player.Cast(1, free: true));
        Assert.Contains(2, player.Hand);
        Assert.DoesNotContain(3, player.Hand);
    }

    [Fact]
    public void Cast_LegacyCounter_KeepsAbstractAnswerBehavior()
    {
        var game = CounterGame(false, Counter("Sparse", ""));
        Assert.True(game.Player!.Cast(1, free: true));
        Assert.DoesNotContain(2, game.Player.Hand);
        Assert.Equal(0, game.SyntheticCounterAttempts);
    }

    [Theory]
    [InlineData(3, false, false, 3)]
    [InlineData(4, false, true, 1)]
    [InlineData(3, true, true, 2)]
    public void Cast_CounterPayment_ReservesPendingLifeLoss(int life, bool mana, bool defend, int remaining)
    {
        var grant = Spell("Grant", 0) with
        {
            Effects = [new Effect(EffectKind.LifeForMana, Trigger.Continuous, 2) { LifePaymentColor = ManaColor.Black }],
        };
        var answer = Counter("Answer", "Counter target spell.") with { CastingCost = GoldfishCostParser.Parse("{B}") };
        var game = CounterGame(true, answer, grant);
        var player = game.Player!;
        game.Life = life;
        Assert.True(player.Hand.Remove(3));
        player.Board.Add(new GoldfishPlayer.Permanent(grant, 3, -1, false, false, 0));
        if (mana)
        {
            player.Mana.Float(new Mana(ManaColor.Black, 1));
        }

        Assert.Equal(defend, player.Cast(1, free: true));
        Assert.Equal(!defend, player.Hand.Contains(2));
        Assert.Equal(remaining, game.Life);
        Assert.False(game.Finished);
    }

    [Theory]
    [InlineData("Counter target spell.", true)]
    [InlineData("Counter target creature spell.", false)]
    public void Combo_OneCounterWindow_OnlyCommitsRealCastsAndPaidPieces(string defense, bool defended)
    {
        var listener = Spell("Observer", 0) with { Effects = [new Effect(EffectKind.Charge, Trigger.SpellCast, 1)] };
        var game = ComboGame(GoldfishRival.Answer.Counterspell, Spell("First", 1), Spell("Second", 2),
            Counter("Defense", defense), listener);
        var player = game.Player!;
        var observer = Place(player, 4);
        player.Mana.Float(new Mana(ManaColor.Colorless, 3));

        Assert.Equal(defended, player.Driver.ResolveComboPieces([1, 2], null, []));

        Assert.Equal(1, game.SyntheticCounterAttempts);
        Assert.Equal(defended ? 0 : 1, game.Statistics!.Counters);
        Assert.Equal(defended ? 0 : 1, game.Statistics.Stopped);
        Assert.Equal(defended ? 3 : 1, player.SpellsCastThisTurn);
        Assert.Equal(player.SpellsCastThisTurn, observer.Charge);
        Assert.DoesNotContain(1, player.Hand);
        Assert.Equal(!defended, player.Hand.Contains(2));
        Assert.Equal(!defended, player.Hand.Contains(3));
        Assert.Equal(!defended, player.Mana.Pay(new Cost { Generic = 2 }, spend: false));
        Assert.False(player.Mana.Pay(new Cost { Generic = 3 }, spend: false));
        Assert.True(game.Rivals[0].Use(GoldfishRival.Answer.Counterspell, 1));
    }

    [Fact]
    public void Combo_RequiredSpellIsNotConsumedAsProtection()
    {
        var game = ComboGame(GoldfishRival.Answer.Counterspell, Spell("First", 0), Counter("Needed", "Counter target spell."));
        var player = game.Player!;
        Assert.False(player.Driver.ResolveComboPieces([1, 2], null, []));
        Assert.Equal(1, player.SpellsCastThisTurn);
        Assert.Contains(2, player.Hand);
    }

    [Fact]
    public void Combo_CastTriggerEndsGame_BeforeSpellOrLaterPiecesResolve()
    {
        var listener = Spell("Doom", 0) with { Effects = [new Effect(EffectKind.LifeLoss, Trigger.SpellCast, 50)] };
        var game = ComboGame(GoldfishRival.Answer.Counterspell, TableAnswerTestDecks.Body("First", 1, 0), Spell("Second", 0), listener);
        var player = game.Player!;
        Place(player, 3);

        Assert.False(player.Driver.ResolveComboPieces([1, 2], null, []));
        Assert.True(game.Finished);
        Assert.DoesNotContain(player.Board, p => p.Id == 1);
        Assert.Contains(2, player.Hand);
        Assert.Equal(1, player.SpellsCastThisTurn);
        Assert.Equal(0, game.SyntheticCounterAttempts);
    }

    [Fact]
    public void Combo_FirstSpellDiscardsLaterPiece_DoesNotCastMissingCard()
    {
        var wheel = Spell("First", 0) with
        {
            Effects = [new Effect(EffectKind.ExchangeHand, Trigger.Resolution, 1)],
        };
        var game = ComboGame(GoldfishRival.Answer.Blank, wheel, Spell("Second", 6));
        var player = game.Player!;
        player.Hand.RemoveAll(id => id > 2);
        player.Mana.Float(new Mana(ManaColor.Colorless, 6));

        Assert.False(player.Driver.ResolveComboPieces([1, 2], null, []));
        Assert.DoesNotContain(2, player.Hand);
        Assert.Equal(1, player.SpellsCastThisTurn);
        Assert.True(player.Mana.Pay(new Cost { Generic = 6 }, spend: false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Combo_BoardOnly_NoCounterTargetAndOneRemovalWindow(bool removal)
    {
        var game = ComboGame(removal ? GoldfishRival.Answer.Removal : GoldfishRival.Answer.Counterspell,
            TableAnswerTestDecks.Body("Core", 1, 0));
        var player = game.Player!;
        var piece = Place(player, 1);
        Assert.Equal(!removal, player.Driver.ResolveComboPieces([], [piece], []));
        Assert.Equal(removal, piece.Removed);
        Assert.Equal(0, player.SpellsCastThisTurn);
        Assert.Equal(0, game.SyntheticCounterAttempts);
        Assert.Equal(removal ? 1 : 0, game.Statistics!.Stopped);
        Assert.True(game.Rivals[0].Use(removal ? GoldfishRival.Answer.Removal : GoldfishRival.Answer.Counterspell, 1));
    }

    [Theory]
    [InlineData("Target creature gains hexproof until end of turn.", false, false)]
    [InlineData("You gain hexproof until end of turn.", true, false)]
    [InlineData("Target player gains hexproof until end of turn.", false, false)]
    [InlineData("Target creature you control gains hexproof until end of turn.", true, true)]
    [InlineData("Target creature gains hexproof until end of turn. (It can't be the target of spells or abilities your opponents control.)", true, true)]
    [InlineData("Target artifact gains “{T}: Target creature gains hexproof until end of turn.”", true, false)]
    [InlineData("Target permanent gains hexproof until end of turn.", false, true)]
    [InlineData("Target artifact gains hexproof until end of turn.", false, true)]
    [InlineData("Target nonland permanent you control gains hexproof until end of turn.", false, true)]
    [InlineData("Target creature an opponent controls gains hexproof until end of turn.", true, false)]
    [InlineData("Target permanent gains hexproof until end of turn. Draw a card.", false, false)]
    public void Combo_Removal_OnlyCastsProtectionForActualRecipient(string text, bool creature, bool saves)
    {
        var piece = creature ? TableAnswerTestDecks.Body("Core", 1, 0)
            : Spell("Core", 0) with { IsPermanent = true, Types = CardType.Artifact };
        var game = ComboGame(GoldfishRival.Answer.Removal, piece, Protection("Ward", text));
        var player = game.Player!;
        var target = Place(player, 1);
        Assert.Equal(saves, player.Driver.ResolveComboPieces([], [target], []));
        Assert.Equal(!saves, target.Removed);
        Assert.Equal(saves, target.TemporaryHexproof);
        Assert.Equal(!saves, player.Hand.Contains(2));
        Assert.Equal(saves ? 1 : 0, player.SpellsCastThisTurn);
    }

    [Fact]
    public void Combo_Removal_GrantedRestrictionPreventsNongreenProtection()
    {
        var game = ComboGame(GoldfishRival.Answer.Removal, TableAnswerTestDecks.Body("Core", 1, 0),
            Protection("Ward", "Target creature gains hexproof until end of turn."),
            TableAnswerTestDecks.Body("Grant", 1, 0) with { OracleText = "Other creatures you control can't be the targets of nongreen spells or abilities from nongreen sources." });
        var player = game.Player!;
        var target = Place(player, 1);
        Place(player, 3);
        player.Driver.ResolveComboPieces([], [target], []);
        Assert.Contains(2, player.Hand);
        Assert.Equal(0, player.SpellsCastThisTurn);
    }

    [Fact]
    public void Combo_Removal_BoundTeamProtectionResolvesForAllPermanents()
    {
        var game = ComboGame(GoldfishRival.Answer.Removal, TableAnswerTestDecks.Body("Core", 1, 0),
            Protection("Heroic Intervention", "Permanents you control gain hexproof and indestructible until end of turn."),
            TableAnswerTestDecks.Body("Other", 1, 0));
        var player = game.Player!;
        var target = Place(player, 1);
        var other = Place(player, 3);
        Assert.True(player.Driver.ResolveComboPieces([], [target], []));
        Assert.True(target.TemporaryHexproof && other.TemporaryHexproof);
        Assert.True(target.TemporaryIndestructible && other.TemporaryIndestructible);
        Assert.Equal(1, player.SpellsCastThisTurn);
    }

    [Fact]
    public void Combo_Removal_TargetGoneOnResolution_NoGrantOrRetarget()
    {
        var observer = Spell("Cast observer", 0) with
        {
            Effects = [new Effect(EffectKind.DestroyPermanents, Trigger.SpellCast, 1) { TappedCreaturesOnly = true }],
        };
        var game = ComboGame(GoldfishRival.Answer.Removal, TableAnswerTestDecks.Body("Core", 1, 0),
            Protection("Ward", "Target creature gains hexproof until end of turn."), observer,
            TableAnswerTestDecks.Body("Other", 1, 0) with
            {
                // Keep graveyard tracking on so we can check the spent answer.
                Effects = [new Effect(EffectKind.ShuffleGraveyard, Trigger.GraveyardFromAnywhere, 1)],
            });
        var player = game.Player!;
        var target = Place(player, 1);
        Place(player, 3);
        var other = Place(player, 4);
        target.Tapped = true;
        Assert.False(player.Driver.ResolveComboPieces([], [target], []));
        Assert.True(target.Removed);
        Assert.False(target.TemporaryHexproof || other.TemporaryHexproof);
        Assert.Equal(1, player.SpellsCastThisTurn);
        Assert.Contains(2, player.Graveyard);
    }

    private static GoldfishCard Protection(string name, string text) =>
        GoldfishCardProfilerTests.Profile(GoldfishCardProfilerTests.Card(name, "Instant", text, "{0}"))
            .Library.First(card => card.Name == name);

    [Fact]
    public void Combo_CatalogPaymentPreflight_LeavesManaToPayEachSpell()
    {
        var first = Spell("First", 1);
        var second = Spell("Second", 1);
        var combo = new GoldfishCombo([first.Name, second.Name], GoldfishComboResult.Win);
        var game = new GoldfishGame(Deck([Blank], [Land, Land, first, second], combo), null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, useStack: true);
        game.Play();
        Assert.Equal(GoldfishStatistics.Outcome.Combo, game.Result);
        Assert.Equal(2, game.Turn);
        Assert.Equal(2, game.Player!.SpellsCastThisTurn);
        Assert.Equal(2, game.Player.Board.Count(p => p.Land && p.Tapped));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Combo_RemovalWaitsForFirstPermanent_AndDoesNotTouchLaterPiecesIfStopped(bool defend)
    {
        var game = ComboGame(GoldfishRival.Answer.Removal, TableAnswerTestDecks.Body("Core", 2, 1), Spell("Second", 1),
            defend ? Counter("Guard", "Counter target spell.") : Counter("Wrong", "Counter target creature spell."));
        var player = game.Player!;
        player.Mana.Float(new Mana(ManaColor.Colorless, 2));

        Assert.Equal(defend, player.Driver.ResolveComboPieces([1, 2], null, []));
        Assert.Equal(defend, player.Board.Any(p => p.Id == 1));
        Assert.Equal(!defend, player.Hand.Contains(2));
        Assert.Equal(!defend, player.Mana.Pay(new Cost { Generic = 1 }, spend: false));
        Assert.Equal(defend ? 3 : 1, player.SpellsCastThisTurn);
        Assert.Equal(defend ? 0 : 1, game.Statistics!.Stopped);
        Assert.True(game.Rivals[0].Use(GoldfishRival.Answer.Removal, 1));
    }

    [Fact]
    public void Combo_AdditionalSacrificePaidBeforeCounter_SparesRequiredCreature()
    {
        var first = Spell("First", 0) with
        {
            Types = CardType.Sorcery,
            SpellMode = new(CardType.Sorcery, [], GoldfishSpellAction.SearchToHand) { SacrificeCreature = true },
        };
        var game = ComboGame(GoldfishRival.Answer.Counterspell, first, Spell("Second", 0),
            TableAnswerTestDecks.Body("Required", 1, 0), TableAnswerTestDecks.Body("Spare", 2, 0));
        var player = game.Player!;
        var required = Place(player, 3);
        var spare = Place(player, 4);
        Assert.False(player.Driver.ResolveComboPieces([1, 2], [required], []));

        Assert.True(spare.Removed);
        Assert.False(required.Removed);
        Assert.Contains(2, player.Hand);
        Assert.Equal(1, game.SyntheticCounterAttempts);
    }

    [Fact]
    public void Combo_CastTriggerInvalidatesChosenTarget_DoesNotRetargetOrCastLaterPiece()
    {
        var pump = Spell("Pump", 0) with
        {
            Types = CardType.Instant,
            SpellMode = new(CardType.Instant, [], GoldfishSpellAction.GrantDoubleStrike),
        };
        var sweeper = Spell("Cast observer", 0) with
        {
            Effects = [new Effect(EffectKind.DestroyPermanents, Trigger.SpellCast, 1) { TappedCreaturesOnly = true }],
        };
        var game = ComboGame(GoldfishRival.Answer.Blank, pump, Spell("Second", 0), sweeper,
            TableAnswerTestDecks.Body("Recipient", 2, 0));
        var player = game.Player!;
        Place(player, 3);
        var target = Place(player, 4);
        target.Tapped = true;
        Assert.False(player.Driver.ResolveComboPieces([1, 2], null, []));
        Assert.True(target.Removed);
        Assert.Equal(1, player.SpellsCastThisTurn);
        Assert.Contains(2, player.Hand);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Combo_UncounterableOpener_OffersFirstLegalCounterUnlessRemovalWasUsed(bool removal)
    {
        var opener = TableAnswerTestDecks.Body("First", 1, 0) with { OracleText = "This spell can't be countered." };
        var game = ComboGame([removal ? GoldfishRival.Answer.Removal : GoldfishRival.Answer.Counterspell,
            GoldfishRival.Answer.Counterspell], opener, Spell("Second", 0), Spell("Third", 0),
            removal ? Counter("Answer", "Counter target spell.") : Blank);
        var player = game.Player!;
        Assert.Equal(removal, player.Driver.ResolveComboPieces([1, 2, 3], null, []));
        Assert.Equal(removal ? 0 : 1, game.SyntheticCounterAttempts);
        Assert.Contains(player.Board, p => p.Id == 1);
        Assert.Equal(!removal, player.Hand.Contains(3));
        Assert.Equal(removal ? 4 : 2, player.SpellsCastThisTurn);
        Assert.True(game.Rivals[0].Use(GoldfishRival.Answer.Counterspell, 1));
    }

    private static GoldfishPlayer.Permanent Place(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        var permanent = new GoldfishPlayer.Permanent(player.Card(id), id, -1, false, false, 1);
        player.Board.Add(permanent);
        return permanent;
    }

    private static GoldfishGame ComboGame(GoldfishRival.Answer answer, params GoldfishCard[] pieces) =>
        ComboGame([answer, answer], pieces);

    private static GoldfishGame ComboGame(GoldfishRival.Answer[] answers, params GoldfishCard[] pieces)
    {
        var game = new GoldfishGame(Deck([Blank], pieces), PodProfile.ForBracket(3), 1, 0, new GoldfishStatistics(),
            new GoldfishScript
            {
                KeepOpeningHand = true,
                KeepDeckOrder = true,
                RivalAnswers = [answers, [], []],
                RivalRoll = _ => 0,
            }, useStack: true);
        game.Player!.Open();
        game.Player.BeginTriggerTurn();
        return game;
    }

    private static GoldfishCard Counter(string name, string text) => Spell(name, 0) with
    {
        Types = CardType.Instant,
        Answers = Answer.Counterspell,
        OracleText = text,
    };

    private static GoldfishGame CounterGame(bool stack, params GoldfishCard[] answers)
    {
        var payoff = Spell("Payoff", 7) with
        {
            Types = CardType.Sorcery,
            Effects = [new Effect(EffectKind.LifeLoss, Trigger.Resolution, 1)],
        };
        var script = new GoldfishScript
        {
            KeepDeckOrder = true,
            KeepOpeningHand = true,
            RivalAnswers = [[GoldfishRival.Answer.Counterspell], [], []],
            RivalRoll = _ => 0,
        };
        var game = new GoldfishGame(Deck([Blank], [payoff, .. answers]), PodProfile.ForBracket(3), 1, 0, null,
            script, useStack: stack);
        game.Player!.Open();
        return game;
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    public void Cast_OptionalDraw_ReservesLifeForSpellBelowTrigger(int life, int drawn)
    {
        var listener = Spell("Cast observer", 0) with
        {
            Effects = [new Effect(EffectKind.Draw, Trigger.SpellCast, 1) { OptionalDraw = true, DrawLifeLoss = 1 }],
        };
        var spell = Spell("Payoff", 0) with
        {
            Types = CardType.Sorcery,
            Effects = [new Effect(EffectKind.LifeLoss, Trigger.Resolution, 1)],
        };
        var game = new GoldfishGame(Deck([Blank], [listener, spell]), null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, useStack: true);
        game.Life = life;
        var player = game.Player!;
        player.Open();
        Assert.True(player.Hand.Remove(1));
        player.Board.Add(new GoldfishPlayer.Permanent(listener, 1, -1, false, false, 0));
        int before = player.Hand.Count;
        Assert.True(player.Cast(2));
        Assert.Equal(before - 1 + drawn, player.Hand.Count);
        Assert.Equal(1, game.Life);
        Assert.False(game.Finished);
    }

    [Fact]
    public void EventBudget_FirstExcessEvent_StopsEvenWithoutListeners()
    {
        var game = Solo(Spell("Blank", 0));
        var player = game.Player!;
        player.Fire(Trigger.CardDrawn, GoldfishTriggerQueue.Limit);
        Assert.False(game.Finished);
        player.Fire(Trigger.CardDrawn);
        Assert.Equal("Trigger limit", game.StackStopReason);
        Assert.True(game.Finished);
    }

    [Fact]
    public void LifeGain_RepeatingMandatoryListener_StopsAtBudgetInsteadOfDroppingTrigger()
    {
        var game = Solo(Spell("Repeater", 0) with
        {
            Effects = [new Effect(EffectKind.LifeGain, Trigger.LifeGained, 1)],
        });
        game.Player!.Fire(Trigger.LifeGained);
        Assert.Equal("Trigger limit", game.StackStopReason);
        Assert.Equal(40 + GoldfishTriggerQueue.Limit, game.Life);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 1)]
    public void EndStep_OptionalDraw_ReservesLifeForPendingLoss(int life, int drawn)
    {
        var card = Spell("Observer", 0) with
        {
            Effects = [
                new Effect(EffectKind.Draw, Trigger.EndStep, 1) { OptionalDraw = true, DrawLifeLoss = 1 },
                new Effect(EffectKind.LifeLoss, Trigger.EndStep, 1)],
        };
        var game = Solo(card);
        var player = game.Player!;
        game.Life = life;
        int before = player.Hand.Count;
        player.Fire(Trigger.EndStep);
        Assert.Equal(before + drawn, player.Hand.Count);
        Assert.Equal(1, game.Life);
        Assert.False(game.Finished);
    }

    [Fact]
    public void EndStep_FrameLimit_ReportsIncompleteGameWithoutDeclaringWinner()
    {
        var card = Spell("Observer", 0) with
        {
            Effects = Enumerable.Repeat(new Effect(EffectKind.LifeGain, Trigger.EndStep, 1), 5).ToArray(),
        };
        var game = Solo(card);
        game.Player!.Fire(Trigger.EndStep, GoldfishTriggerQueue.Limit);
        Assert.Equal("Frame limit", game.StackStopReason);
        Assert.True(game.Finished);
        Assert.Equal(default, game.Result);
        Assert.Equal(40, game.Life);
    }

    private static GoldfishGame Solo(GoldfishCard card)
    {
        var game = new GoldfishGame(Deck([Blank], [card]), null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, useStack: true);
        var player = game.Player!;
        player.Open();
        Assert.True(player.Hand.Remove(1));
        player.Board.Add(new GoldfishPlayer.Permanent(card, 1, -1, false, false, card.Power));
        player.BeginTriggerTurn();
        return game;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EventBudget_EmptyEventsAndTwoListeners_ChargesOnceAndResetsNextTurn(bool stack)
    {
        var card = Spell("Observer", 0) with
        {
            Effects = [
                new Effect(EffectKind.LifeLoss, Trigger.EndStep, 1),
                new Effect(EffectKind.LifeLoss, Trigger.EndStep, 2),
                new Effect(EffectKind.LifeLoss, Trigger.LifeGained, 1)],
        };
        var game = new GoldfishGame(Deck([Blank], [card]), null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, useStack: stack);
        var player = game.Player!;
        player.Open();
        Assert.True(player.Hand.Remove(1));
        player.Board.Add(new GoldfishPlayer.Permanent(card, 1, -1, false, false, card.Power));
        player.BeginTriggerTurn();
        for (int i = 1; i < GoldfishTriggerQueue.Limit; i++)
        {
            player.QueueTrigger(Trigger.CardDrawn);
        }
        player.Fire(Trigger.EndStep);
        Assert.False(game.Finished);
        Assert.Equal(37, game.Life);

        player.BeginTriggerTurn();
        player.Fire(Trigger.EndStep);
        Assert.Equal(34, game.Life);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void EndStep_LifeGainTriggersLethalLoss_OnlyStackResolvesBeforeNextGain(bool stack, bool lethal)
    {
        var card = Spell("Listener", 0) with
        {
            Effects = [
                new Effect(EffectKind.LifeGain, Trigger.EndStep, 1),
                new Effect(EffectKind.LifeGain, Trigger.EndStep, 5),
                new Effect(EffectKind.LifeLoss, Trigger.LifeGained, 2)],
        };
        var game = new GoldfishGame(Deck([Blank], [card]), null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, useStack: stack);
        game.Life = 1;
        var player = game.Player!;
        player.Open();
        Assert.True(player.Hand.Remove(1));
        player.Board.Add(new GoldfishPlayer.Permanent(card, 1, -1, false, false, card.Power));
        player.Fire(Trigger.EndStep);

        Assert.Equal(lethal, game.Finished);
        Assert.Equal(lethal ? 0 : 3, game.Life);
    }
}
