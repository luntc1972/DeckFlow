using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishStatistics;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using RivalAnswer = DeckFlow.Core.Goldfish.GoldfishRival.Answer;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishGameTests
{
    private static GoldfishScript Script => new()
    {
        KeepDeckOrder = true,
        KeepOpeningHand = true,
        RivalWinTurn = PodRules.TurnLimit + 1,
        RivalRoll = _ => 0,
        RivalAnswers = [[], [], []],
        CombatRoll = () => .99,
    };

    [Fact]
    public void TutorCompletesComboAndBoardPieceIsNotChargedAgain()
    {
        GoldfishCard piece = Spell("Engine", 1) with { IsPermanent = true, Types = CardType.Artifact };
        GoldfishCard payoff = Spell("Payoff", 2) with { Types = CardType.Instant };
        GoldfishCard tutor = Spell("Tutor", 0) with { Search = new Tutor(CardType.None, null, Destination.Hand) };
        var combo = new GoldfishCombo([piece.Name, payoff.Name]);
        GoldfishDeck fast = Deck([Blank], [Land, Land, Land, piece, tutor, Blank, Blank, Blank, payoff], combo);
        GoldfishCard creature = Spell("Creature", 1) with { IsPermanent = true, IsCreature = true, Power = 12 };

        GoldfishGame game = Play(fast);
        Assert.Equal(Outcome.Combo, game.Result);
        Assert.Equal(2, game.Turn);
        GoldfishGame creatures = Play(Deck([creature], [Land, Blank]));
        Assert.NotEqual(Outcome.Combo, creatures.Result);
        Assert.True(game.Turn < creatures.Turn);

        var creatureTutor = tutor with { Search = new Tutor(CardType.Creature, null, Destination.Hand) };
        GoldfishCard legalTarget = creature with { Name = "Legal target", Power = 0 };
        GoldfishCard[] restrictedLibrary =
            [Land, Land, piece, creatureTutor, .. Enumerable.Repeat(Blank, 30), legalTarget, payoff];
        GoldfishGame restricted = Play(Deck([Blank], restrictedLibrary, combo));
        GoldfishPlayer restrictedPlayer = restricted.Player!;
        Assert.DoesNotContain(restrictedPlayer.Hand, id => restrictedPlayer.Card(id).Name == payoff.Name);
        Assert.Contains(restrictedPlayer.Library.ToArray(), id => restrictedPlayer.Card(id).Name == payoff.Name);
        Assert.Contains(restrictedPlayer.Board, permanent => permanent.Card == legalTarget);
        Assert.Equal(Outcome.None, restricted.Result);

        GoldfishCard bluePayoff = payoff with
        {
            CastingCost = new Cost { Generic = 1, Symbols = [new Symbol(ManaColor.Blue)] },
        };
        GoldfishGame missingColor = Play(Deck([Blank], [Land, Land, Land, piece, bluePayoff], combo));
        Assert.Equal(Outcome.None, missingColor.Result);
    }

    [Fact]
    public void ScriptedPodWinIsNoEarlierThanSoloWin()
    {
        GoldfishCard commander = Spell("Commander", 1) with
        {
            IsPermanent = true,
            IsCreature = true,
            Power = 21,
            HasHaste = true,
        };
        GoldfishDeck deck = Deck([commander], [Land]);
        GoldfishGame solo = Play(deck);
        GoldfishGame pod = Play(deck, PodProfile.ForBracket(3));
        Assert.Equal(Outcome.CommanderDamage, solo.Result);
        Assert.Equal(Outcome.CommanderDamage, pod.Result);
        Assert.True(pod.Turn >= solo.Turn);
        Assert.All(pod.Rivals, rival => Assert.Equal(21, rival.CommanderDamage[0]));
    }

    [Fact]
    public void RivalMustDrawAndPayForItsSingleAnswer()
    {
        double roll = 0;
        RivalAnswer[] library = [.. new RivalAnswer[7], RivalAnswer.Counterspell];
        var rival = new GoldfishRival(PodProfile.ForBracket(3), new Random(1), 0, Script with
        {
            RivalAnswers = [library, [], []],
            RivalRoll = _ => roll,
        });

        Assert.False(rival.Use(RivalAnswer.Counterspell, 1));
        rival.Draw();
        roll = .9;
        Assert.False(rival.Use(RivalAnswer.Counterspell, 1));
        roll = 0;
        Assert.True(rival.Use(RivalAnswer.Counterspell, 1));
        Assert.False(rival.Use(RivalAnswer.Counterspell, 1));
    }

    [Fact]
    public void CommanderTaxCountsCounteredCastsAndTracksPartnersSeparately()
    {
        GoldfishCard commander = Spell("Alpha", 1) with { IsPermanent = true, IsCreature = true, HasBoardProtection = true };
        GoldfishCard partner = commander with { Name = "Beta" };
        var stats = new GoldfishStatistics();
        var game = new GoldfishGame(Deck([commander, partner], [Land]), PodProfile.ForBracket(3), 1, 0, stats,
            Script with { RivalAnswers = [[RivalAnswer.Counterspell], [], []] });
        GoldfishPlayer player = game.Player!;
        player.Cast(0);
        Assert.Empty(player.Board);
        Assert.Equal(1, stats.Counters);
        player.Cast(0);
        player.Remove(Assert.Single(player.Board));
        Assert.Equal(4, player.Tax(0));
        Assert.Equal(0, player.Tax(1));
        player.EnterLand(2, tapped: false);
        Assert.False(player.Mana.Pay(commander.CastingCost, player.Tax(0), spend: false));
        Assert.True(player.Mana.Pay(partner.CastingCost, player.Tax(1), spend: false));
        Assert.False(player.CommanderInPlay[0]);
    }

    [Fact]
    public void SweeperRestartsClockAndDelaysBracketThreeWin()
    {
        var game = new GoldfishGame(Deck([Blank], [Land]), PodProfile.ForBracket(3), 1, 0, null, Script);
        foreach (var rival in game.Rivals)
        {
            rival.Pressure = 3;
            rival.WinTurn = 6;
        }

        Assert.True(game.CanSweep);
        game.Sweep();
        Assert.All(game.Rivals, rival =>
        {
            Assert.Equal(0, rival.Pressure);
            Assert.Equal(7, rival.WinTurn);
        });
    }

    [Fact]
    public void CreatureManaRequiresHasteOrAnEarlierTurn()
    {
        GoldfishCard birds = Spell("Birds of Paradise", 1) with
        {
            IsPermanent = true,
            IsCreature = true,
            PermanentMana = new Mana(GoldfishMana.AnyColor, 1),
        };
        GoldfishCard payoff = Spell("Drain", 1) with { Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40)] };

        Assert.Equal(2, Play(Deck([Blank], [Land, birds, payoff])).Turn);
        Assert.Equal(1, Play(Deck([Blank], [Land, birds with { HasHaste = true }, payoff])).Turn);
    }

    [Fact]
    public void RitualCanPayImmediatelyButCannotFloatToTheNextTurn()
    {
        GoldfishCard ritual = Spell("Ritual", 1) with { RitualMana = new Mana(ManaColor.Black, 3) };
        GoldfishCard payoff = Spell("Drain", 3) with { Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40)] };

        Assert.Equal(1, Play(Deck([Blank], [Land, ritual, payoff])).Turn);
        GoldfishGame delayed = Play(Deck([Blank], [Land, ritual, Blank, Blank, Blank, Blank, Blank, Blank, payoff]));
        Assert.Equal(Outcome.None, delayed.Result);
    }

    [Fact]
    public void ModalLandUsesItsDropAndItsSpellFaceCannotAlsoResolve()
    {
        GoldfishCard modal = Land with
        {
            Name = "Modal",
            IsLand = false,
            CastingCost = new Cost(),
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 40)],
        };
        GoldfishGame game = Play(Deck([Blank], [modal]));
        GoldfishPlayer player = game.Player!;
        Assert.Equal(Outcome.None, game.Result);
        Assert.DoesNotContain(player.Hand, id => player.Card(id).Name == modal.Name);
        Assert.True(Assert.Single(player.Board).Land);
    }

    [Fact]
    public void AttackTriggerRequiresADeclaredAttack()
    {
        GoldfishCard attacker = Spell("Attacker", 1) with
        {
            IsPermanent = true,
            IsCreature = true,
            Power = 1,
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.SelfAttack, 40)],
        };
        GoldfishGame game = Play(Deck([attacker], [Land]));
        Assert.Equal(Outcome.Drain, game.Result);
        Assert.Equal(2, game.Turn);
    }

    [Fact]
    public void TypedRampFindsLegalNonbasicAndTreasurePaysOnce()
    {
        GoldfishCard ramp = Spell("Farseek", 1) with
        {
            LandsToBattlefield = 1,
            SearchedLandTypes = ManaColor.Blue,
            SearchedLandsEnterTapped = true,
        };
        GoldfishCard dual = Land with
        {
            Name = "Hallowed Fountain",
            IsBasicLand = false,
            LandTypes = ManaColor.White | ManaColor.Blue,
            LandMana = new Mana(ManaColor.White | ManaColor.Blue, 1),
        };
        GoldfishCard treasure = Spell("Treasure maker", 0) with
        {
            Effects = [new Effect(EffectKind.Treasure, Trigger.Resolution, 1)],
        };
        GoldfishCard redDrain = Spell("Red drain", 1) with
        {
            CastingCost = new Cost { Symbols = [new Symbol(ManaColor.Red)] },
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 10)],
        };
        GoldfishCard blueDrain = redDrain with
        {
            Name = "Blue drain",
            CastingCost = new Cost { Symbols = [new Symbol(ManaColor.Blue)] },
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.Resolution, 30)],
        };
        GoldfishGame game = Play(Deck([Blank],
            [Land, ramp, treasure, redDrain, redDrain, Blank, Blank, Land, blueDrain, dual]));

        Assert.Equal(Outcome.Drain, game.Result);
        Assert.Equal(2, game.Turn);
        Assert.Equal(0, game.Player!.Mana.Treasure);
        Assert.Contains(game.Player!.Board, permanent => permanent.Land && permanent.Card == dual);
        Assert.Contains(game.Player!.Hand, id => game.Player!.Card(id) == redDrain);
    }

    private static GoldfishGame Play(GoldfishDeck deck, PodProfile? profile = null)
    {
        var game = new GoldfishGame(deck, profile, 1, 0, new GoldfishStatistics(), Script);
        game.Play();
        return game;
    }
}
