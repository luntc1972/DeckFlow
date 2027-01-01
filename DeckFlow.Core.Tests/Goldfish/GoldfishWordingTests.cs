using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using ScryfallCardData = DeckFlow.Core.Manabase.ScryfallCardData;
using ScryfallFaceData = DeckFlow.Core.Manabase.ScryfallFaceData;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises supported Oracle wording through both card profiles and scripted game effects.</summary>
public sealed class GoldfishWordingTests
{
    private static GoldfishCard Whisper => Read("Night's Whisper", "Sorcery", "You draw two cards and you lose 2 life.", "{1}{B}");
    private static GoldfishCard Cutthroat => Read("Zulaport Cutthroat", "Creature — Human Rogue Ally",
        "Whenever Zulaport Cutthroat or another creature you control dies, each opponent loses 1 life and you gain 1 life.");
    private static GoldfishCard Warden => Read("Soul Warden", "Creature — Human Cleric",
        "Whenever another creature enters, you gain 1 life.");
    private static GoldfishCard Sheoldred => Read("Sheoldred, the Apocalypse", "Legendary Creature — Phyrexian Praetor",
        "Deathtouch\nWhenever you draw a card, you gain 2 life.\nWhenever an opponent draws a card, they lose 2 life.");
    private static GoldfishCard Thrasios => Read("Thrasios, Triton Hero", "Legendary Creature — Merfolk Wizard",
        "{4}: Scry 1, then reveal the top card of your library. If it's a land card, put it onto the battlefield tapped. Otherwise, draw a card.\nPartner");
    private static GoldfishCard Exploration => Read("Exploration", "Enchantment",
        "You may play an additional land on each of your turns.");

    /// <summary>Recognizes the supported Oracle clauses and reports the clauses left unread.</summary>
    [Fact]
    public void ReadsSupportedOracleAndReportsUnsupportedClauses()
    {
        Assert.All(new[] { Whisper, Cutthroat, Warden, Exploration }, card => Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus));
        Assert.Equal(GoldfishCardStatus.Full, Sheoldred.ReadingStatus);
        Assert.Equal("Whenever an opponent draws a card, they lose 2 life.",
            Assert.Single(Sheoldred.Lines, line => line.FromCardRule).Text);
        Assert.Contains(Sheoldred.Effects, effect => effect.Trigger == Trigger.CardDrawn
            && effect.Kind == EffectKind.LifeGain && !effect.FromReading);
        Assert.Equal(GoldfishLineStatus.Read, Thrasios.Lines[0].Status);
    }

    /// <summary>Guards lethal life payments on casts and activations while resolving triggered life loss.</summary>
    [Fact]
    public void DrawLifeLossIsGuardedForCastsAndActivationsButNotTriggers()
    {
        var activation = Read("Painful engine", "Artifact", "{1}: You draw two cards and you lose 2 life.");
        GoldfishPlayer player = Player([activation], [Whisper, Blank, Blank]);
        player.Resolve(0);
        player.Hand.Add(8);
        player.Mana.Float(new Mana(ManaColor.Black, 3));
        ((GoldfishGame)player.Driver).Life = 2;
        Assert.Equal(GoldfishCastResult.None, player.Policy.CastNext());
        player.Policy.Activate();
        Assert.Single(player.Hand);
        Assert.Equal(2, ((GoldfishGame)player.Driver).Life);

        ((GoldfishGame)player.Driver).Life = 3;
        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
        Assert.Equal(2, player.Hand.Count);
        Assert.Equal(1, ((GoldfishGame)player.Driver).Life);

        var trigger = Read("Painful upkeep", "Enchantment", "At the beginning of your upkeep, you draw two cards and you lose 2 life.");
        player = Player([trigger], [Blank, Blank]);
        player.Resolve(0);
        ((GoldfishGame)player.Driver).Life = 2;
        player.Fire(Trigger.TurnStart);
        Assert.Equal(2, player.Hand.Count);
        Assert.Equal(GoldfishStatistics.Outcome.LifeTotal, ((GoldfishGame)player.Driver).Result);
    }

    /// <summary>Lets the creature resolve even when its mandatory entry trigger can cost the last life.</summary>
    [Fact]
    public void ACreatureCanBeCastEvenIfItsEntryTriggerCostsTheRestOfYourLife()
    {
        var creature = Read("Painful creature", "Creature",
            "When this creature enters, you draw two cards and you lose 2 life.");
        GoldfishPlayer player = Player([creature], [Blank, Blank]);
        ((GoldfishGame)player.Driver).Life = 2;

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
        Assert.Single(player.Board);
        Assert.Equal(2, player.Hand.Count);
        Assert.Equal(GoldfishStatistics.Outcome.LifeTotal, ((GoldfishGame)player.Driver).Result);
    }

    /// <summary>Excludes opening draws and counts the turn draw toward the second-card trigger.</summary>
    [Fact]
    public void OpeningDrawsDoNotTriggerAndTurnDrawCountsTowardSecondCard()
    {
        var second = Read("Second draw", "Artifact", "Whenever you draw your second card each turn, you gain 5 life.");
        GoldfishPlayer player = Player([Sheoldred, second], [Blank, Blank, Blank], open: false);
        player.Resolve(0);
        player.Resolve(1);
        player.Open();
        Assert.Equal(40, ((GoldfishGame)player.Driver).Life);
        player.TakeTurn();
        Assert.Equal(42, ((GoldfishGame)player.Driver).Life);
        player.Draw(2);
        Assert.Equal(51, ((GoldfishGame)player.Driver).Life);
    }

    /// <summary>Records the payoff trigger for all simultaneous deaths regardless of board order.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADeadPayoffSeesTheWholeSweepRegardlessOfBoardOrder(bool reverse)
    {
        GoldfishPlayer player = Player([Cutthroat, Warden], []);
        player.Resolve(reverse ? 1 : 0);
        player.Resolve(reverse ? 0 : 1);
        ((GoldfishGame)player.Driver).Life = 40;
        player.SweepCreatures();

        Assert.Empty(player.Board);
        Assert.Equal(42, ((GoldfishGame)player.Driver).Life);
        Assert.All(((GoldfishGame)player.Driver).Rivals, rival => Assert.Equal(38, rival.Life));
        Assert.All(player.CommanderInPlay, inPlay => Assert.False(inPlay));
    }

    /// <summary>Recognizes creature deaths from both combat and commander removal.</summary>
    [Fact]
    public void CombatAndCommanderRemovalBothCauseDeaths()
    {
        var creature = Spell("Attacker", 0) with { IsCreature = true, IsPermanent = true, Power = 1 };
        GoldfishPlayer player = Player([Cutthroat, creature], [], profile: PodProfile.ForBracket(3));
        player.Resolve(0, entersTapped: true);
        player.Board.Add(new GoldfishPlayer.Permanent(creature, 1, -1, false, false, creature.Power));
        GoldfishCombat.Attack(player);
        Assert.Single(player.Board);
        Assert.Equal(41, ((GoldfishGame)player.Driver).Life);

        player.Remove(Assert.Single(player.Board));
        Assert.Equal(42, ((GoldfishGame)player.Driver).Life);
        Assert.False(player.CommanderInPlay[0]);
    }

    /// <summary>Includes tokens in the modeled other-creature entry and death events.</summary>
    [Fact]
    public void TokensCountAsOtherCreaturesEnteringAndDying()
    {
        var listener = Read("Other creature listener", "Creature",
            "Whenever another creature you control dies, you gain 2 life.");
        var tokens = Read("Tokens", "Sorcery", "Create two 1/1 white Human creature tokens.");
        GoldfishPlayer player = Player([listener, Warden], [tokens]);
        player.Resolve(0);
        player.Resolve(1);
        player.Resolve(9);
        Assert.Equal(42, ((GoldfishGame)player.Driver).Life);
        player.SweepCreatures();
        Assert.Equal(48, ((GoldfishGame)player.Driver).Life);
    }

    /// <summary>Allows independent trigger paths while preventing recursion within a self-feeding path.</summary>
    [Theory]
    [InlineData(40, false)]
    [InlineData(1, true)]
    public void SelfFeedingDataTriggersRepeatOnlyOnIndependentPaths(int lastRivalLife, bool lethal)
    {
        var source = new GoldfishCard
        {
            Name = "Drain listener",
            Effects = [new Effect(EffectKind.TargetOpponentLifeLoss, Trigger.LifeGained, 0) { AmountFromLifeEvent = true }],
        };
        var reply = new GoldfishCard
        {
            Name = "Gain listener",
            Effects = [new Effect(EffectKind.LifeGain, Trigger.OpponentLifeLost, 0) { AmountFromLifeEvent = true }],
        };
        GoldfishPlayer player = Player([source, reply], []);
        Add(player, source);
        Add(player, reply);
        if (lethal)
        {
            ((GoldfishGame)player.Driver).Rivals[1].Life = ((GoldfishGame)player.Driver).Rivals[2].Life = 0;
        }

        ((GoldfishGame)player.Driver).Rivals[0].Life = lastRivalLife;
        player.GainLife(1);
        Assert.Equal(lastRivalLife - 1, ((GoldfishGame)player.Driver).Rivals[0].Life);
        Assert.Equal(lethal, ((GoldfishGame)player.Driver).Finished);
        Assert.Equal(lethal ? 41 : 42, ((GoldfishGame)player.Driver).Life);
        if (!lethal)
        {
            player.GainLife(1);
            Assert.Equal(38, ((GoldfishGame)player.Driver).Rivals[0].Life);
            Assert.Equal(44, ((GoldfishGame)player.Driver).Life);
        }
    }

    /// <summary>Lets a finite chain of distinct effects produce a win.</summary>
    [Fact]
    public void AFiniteChainOfDifferentAbilitiesCanWin()
    {
        var first = Read("Life listener", "Enchantment", "Whenever you gain life, target opponent loses 1 life.");
        var last = new GoldfishCard
        {
            Name = "Drain listener",
            Effects = [new Effect(EffectKind.OpponentLifeLoss, Trigger.OpponentLifeLost, 2)],
        };
        GoldfishPlayer player = Player([first, last], []);
        player.Resolve(0);
        Add(player, last);
        foreach (GoldfishRival rival in ((GoldfishGame)player.Driver).Rivals)
        {
            rival.Life = 2;
        }

        player.GainLife(1);

        Assert.Equal(GoldfishStatistics.Outcome.Drain, ((GoldfishGame)player.Driver).Result);
        Assert.All(((GoldfishGame)player.Driver).Rivals, rival => Assert.False(rival.Alive));
    }

    /// <summary>Selects the lowest-life eligible rival and gains life from the amount actually drained.</summary>
    [Fact]
    public void DrainTargetsLowestLivingSeatAndCanGainTotalLifeLost()
    {
        var target = Read("Targeted drain", "Sorcery", "Target opponent loses 2 life.");
        var each = Read("Life lost drain", "Sorcery", "Each opponent loses 3 life. You gain life equal to the life lost this way.");
        GoldfishPlayer player = Player([target, each], []);
        ((GoldfishGame)player.Driver).Rivals[0].Life = 0;
        ((GoldfishGame)player.Driver).Rivals[1].Life = ((GoldfishGame)player.Driver).Rivals[2].Life = 10;
        player.Resolve(0);
        Assert.Equal(8, ((GoldfishGame)player.Driver).Rivals[1].Life);
        Assert.Equal(10, ((GoldfishGame)player.Driver).Rivals[2].Life);
        player.Resolve(1);
        Assert.Equal(46, ((GoldfishGame)player.Driver).Life);
    }

    /// <summary>Stops resolving further trigger events once the turn budget is exhausted.</summary>
    [Fact]
    public void TriggerEventsStopAtTheTurnBudget()
    {
        var listener = Read("Draw listener", "Enchantment", "Whenever you draw a card, you gain 1 life.");
        GoldfishPlayer player = Player([listener], []);
        player.Resolve(0);
        for (int i = 0; i < 1_010; i++)
        {
            player.PutOnTop(1);
            player.Draw(1);
        }

        Assert.Equal(540, ((GoldfishGame)player.Driver).Life);
    }

    /// <summary>Enforces colored activation costs, tap readiness, and the activation cap.</summary>
    [Fact]
    public void ActivationsRespectColoredCostsTapReadinessAndCap()
    {
        var engine = Read("Engine", "Artifact", "{2}: Draw a card.");
        var tap = Read("Creature engine", "Creature", "{B}, {T}: You gain 1 life.");
        GoldfishPlayer player = Player([engine, tap], []);
        player.Resolve(0);
        player.Resolve(1);
        player.Mana.Float(new Mana(ManaColor.White, 20));
        player.Policy.Activate();
        Assert.Equal(5, player.Hand.Count);
        Assert.Equal(40, ((GoldfishGame)player.Driver).Life);

        GoldfishPlayer ready = Player([tap], []);
        var permanent = new GoldfishPlayer.Permanent(tap, 0, -1, false, false, 1);
        ready.Board.Add(permanent);
        ready.Mana.Float(new Mana(ManaColor.White, 2));
        ready.Policy.Activate();
        Assert.False(permanent.Tapped);
        ready.Mana.Float(new Mana(ManaColor.Black, 2));
        ready.Policy.Activate();
        Assert.True(permanent.Tapped);
        Assert.Equal(41, ((GoldfishGame)ready.Driver).Life);
    }

    /// <summary>Preserves a ready lethal attacker instead of tapping it for an activation.</summary>
    [Fact]
    public void AReadyLethalAttackerSkipsItsTapActivation()
    {
        var creature = Read("Lethal creature", "Creature", "{B}, {T}: You gain 1 life.", power: "40");
        GoldfishPlayer player = Player([creature], []);
        player.Board.Add(new GoldfishPlayer.Permanent(creature, 0, -1, false, false, 40));
        player.Mana.Float(new Mana(ManaColor.Black, 1));
        player.Policy.Activate();
        Assert.False(player.Board[0].Tapped);
        Assert.Equal(40, ((GoldfishGame)player.Driver).Life);
        GoldfishCombat.Attack(player);
        Assert.Equal(2, ((GoldfishGame)player.Driver).Rivals.Count(rival => rival.Alive));
    }

    /// <summary>Pays for the draw activation only when the pilot can hold its answer mana.</summary>
    [Fact]
    public void DrawActivationLeavesManaForAHeldAnswer()
    {
        var engine = Read("Engine", "Artifact", "{2}: Draw a card.");
        var answer = Spell("Held answer", 2) with { IsInstantSpeed = true, Answers = Answer.Counterspell };
        GoldfishPlayer player = null!;
        int handAtCombat = 0;
        var script = new GoldfishScript
        {
            KeepDeckOrder = true,
            KeepOpeningHand = true,
            RivalAnswers = [[], [], []],
            RivalWinTurn = 4,
            CombatRoll = () =>
            {
                if (((GoldfishGame)player.Driver).Turn == 3)
                {
                    handAtCombat = player.Hand.Count;
                }

                return .99;
            },
        };
        player = new GoldfishGame(Deck([engine], [answer]), PodProfile.ForBracket(5), 1, 0, null, script).Player!;
        player.Resolve(0);
        Add(player, Spell("Attacker", 0) with { IsCreature = true, Power = 1 });
        for (int i = 0; i < 4; i++)
        {
            player.Board.Add(new GoldfishPlayer.Permanent(Land, -1, 0, true, false, 0));
        }

        ((GoldfishGame)player.Driver).Play();
        Assert.Equal(9, handAtCombat);
    }

    /// <summary>Lets Thrasios either draw or put a revealed land into play tapped.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThrasiosDrawsOrPlaysATappedLandWithLandfall(bool land)
    {
        var landfall = Read("Landfall engine", "Enchantment", "Whenever a land you control enters, you gain 2 life.");
        GoldfishPlayer player = Player([Thrasios, landfall], [land ? Land : Blank]);
        player.Resolve(0);
        player.Resolve(1);
        player.Mana.Float(new Mana(ManaColor.Blue, 4));
        player.Policy.Activate();
        Assert.Equal(land ? 42 : 40, ((GoldfishGame)player.Driver).Life);
        Assert.Equal(land ? 0 : 1, player.Hand.Count);
        if (land)
        {
            Assert.True(Assert.Single(player.Board, permanent => permanent.Land).Tapped);
        }
    }

    /// <summary>Places both revealed Voyager lands tapped and fires landfall for each.</summary>
    [Fact]
    public void VoyagerRevealsTwoTappedLandsAndFiresLandfallForEach()
    {
        var voyager = Read("U.S.S. Voyager, Lone Wanderer", "Legendary Artifact — Spacecraft",
            "When U.S.S. Voyager enters, reveal cards from the top of your library until you reveal two land cards. Put those land cards onto the battlefield tapped and the rest on the bottom of your library in a random order.");
        var landfall = Read("Landfall engine", "Enchantment", "Whenever a land you control enters, you gain 2 life.");
        var player = Player([voyager, landfall], [Blank, Land, Land, Blank]);
        player.Resolve(1);
        int libraryBefore = player.Library.Length;

        player.Resolve(0);

        Assert.Equal(2, player.Board.Count(permanent => permanent.Land && permanent.Tapped));
        Assert.Equal(44, ((GoldfishGame)player.Driver).Life);
        Assert.Equal(libraryBefore - 2, player.Library.Length);
    }

    /// <summary>Puts Janice's counter on the commander that entered or attacked.</summary>
    [Fact]
    public void JanicePutsTheCounterOnTheCommanderOnEntryAndAttack()
    {
        var janice = Read("Janice Rand, Essential Aide", "Legendary Creature — Human Officer",
            "Whenever a commander you control enters or attacks, put a +1/+1 counter on it, then reveal cards from the top of your library until you reveal a land card. Put that card onto the battlefield tapped and the rest on the bottom of your library in a random order.");
        var commander = Read("Second commander", "Creature", "Haste");
        var player = Player([janice, commander], [Land, Land, Land]);
        player.Resolve(0);
        player.Resolve(1);

        GoldfishCombat.Attack(player);

        Assert.Equal(3, Assert.Single(player.Board, permanent => permanent.Id == 1).Power);
        Assert.Equal(3, player.Board.Count(permanent => permanent.Land));
    }

    /// <summary>Lets Deep Space Nine deploy permanents on both events within the trigger budget.</summary>
    [Fact]
    public void DeepSpaceNinePutsPermanentsInPlayAtEntryAndUpkeepWithinTheEventLimit()
    {
        var station = Read("Deep Space 9", "Legendary Artifact — Spacecraft",
            "When Deep Space 9 enters and at the beginning of your upkeep, exile the top four cards of your library. Put all permanent cards exiled this way onto the battlefield.");
        var creature = Read("Cadet", "Creature", "When this creature enters, you gain 2 life.");
        var caster = Read("Cast listener", "Enchantment", "Whenever you cast a creature spell, you gain 2 life.");
        var player = Player([station, caster], [Land, Blank, creature, Blank, Land, Blank, creature, Blank, Land]);
        player.Resolve(1);
        int libraryBefore = player.Library.Length;
        player.Resolve(0);

        Assert.Equal(42, ((GoldfishGame)player.Driver).Life);
        Assert.False(player.Ready(Assert.Single(player.Board, permanent => permanent.Card == creature)));
        player.Fire(Trigger.TurnStart);
        Assert.Equal(44, ((GoldfishGame)player.Driver).Life);
        Assert.Equal(2, player.Board.Count(permanent => permanent.Land));

        for (int i = 0; i < 1000; i++)
        {
            player.Fire(Trigger.EndStep);
        }
        player.Fire(Trigger.TurnStart);
        Assert.Equal(libraryBefore - 8, player.Library.Length);
    }

    /// <summary>Exiles and plays the Enterprise card only once per turn.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EnterpriseExilesOncePerTurnAndPlaysTheCard(bool land)
    {
        var ship = Read("U.S.S. Enterprise-D, Galaxy-Class", "Legendary Artifact — Spacecraft",
            "Whenever one or more charge counters are put on U.S.S. Enterprise-D for the first time each turn, exile the top card of your library. You may play that card this turn.\nStation");
        var creature = Read("Cadet", "Creature", "When this creature enters, you gain 2 life.");
        var player = Player([ship], [land ? Land : creature, Blank]);
        player.Resolve(0);
        var source = Assert.Single(player.Board);
        int libraryBefore = player.Library.Length;

        player.AddCharge(source, 1);
        player.AddCharge(source, 2);

        Assert.Equal(3, source.Charge);
        Assert.Single(player.PlayableExile);
        Assert.Equal(libraryBefore - 1, player.Library.Length);
        Assert.True(land ? player.Policy.PlayLand() : player.Policy.CastNext(exileOnly: true) == GoldfishCastResult.Progress);
        Assert.Empty(player.PlayableExile);
        Assert.Equal(land ? 40 : 42, ((GoldfishGame)player.Driver).Life);
    }

    /// <summary>Taps eligible officers for Picard after combat within the activation limit.</summary>
    [Theory]
    [InlineData(7, 1)]
    [InlineData(42, 5)]
    public void PicardTapsOfficersAfterCombatUpToTheActivationLimit(int officers, int ships)
    {
        var picard = Read("Captain Jean-Luc Picard", "Legendary Creature — Human Officer",
            "Other creatures you control get +1/+1.\nWhenever you cast a creature or Spacecraft spell, create a 1/1 red Officer creature token.\nTap seven untapped Officers you control: Search your library for a Spacecraft card, put it onto the battlefield with seven charge counters on it, then shuffle.");
        var officer = Read("Cadet", "Creature — Officer", "");
        var ship = Read("Ship", "Artifact — Spacecraft", "Station");
        var player = Player([picard], Enumerable.Repeat(ship, 6).ToArray());
        var source = AddReady(player, picard, 0);
        var attacker = AddReady(player, officer);
        for (int i = 0; i < officers; i++)
        {
            player.Board.Add(new GoldfishPlayer.Permanent(officer, -1, ((GoldfishGame)player.Driver).Turn, false, false, 1));
        }

        GoldfishCombat.Attack(player);
        player.Policy.ActivateCreatureTaps();

        Assert.True(source.Tapped);
        Assert.True(attacker.Tapped);
        Assert.Equal(ships, player.Board.Count(permanent => permanent.Card == ship && permanent.Charge == 7));
        Assert.Equal(ships * 7 + 2, player.Board.Count(permanent => permanent.Tapped));
    }

    /// <summary>Chooses Scott's highest-cost legal creature and uses distinct land names for counters.</summary>
    [Fact]
    public void ScottDeploysTheHighestManaValueCreatureWithDistinctLandCounters()
    {
        var scott = Read("Chief Montgomery Scott", "Legendary Creature — Human Artificer",
            "Strange new worlds — {6}, {T}: You may put a creature or Spacecraft card from your hand onto the battlefield. It enters with X additional +1/+1 counters on it if it's a creature and X additional charge counters on it if it's a Spacecraft, where X is the number of differently named lands you control.");
        var lesser = Read("Lesser", "Creature", "", cost: "{7}");
        var greater = Read("Greater", "Creature", "", cost: "{8}");
        var player = Player([scott], [Land, Land with { Name = "Other land" }, lesser, greater]);
        player.RevealTop();
        player.RevealTop();
        player.Draw(2);
        var source = AddReady(player, scott, 0);
        player.Mana.Float(new Mana(ManaColor.Blue, 6));

        player.Policy.Activate();

        Assert.True(source.Tapped);
        Assert.Equal(2, Assert.Single(player.Board, permanent => permanent.Card == greater).PowerCounters);
        Assert.Equal(lesser, player.Card(Assert.Single(player.Hand)));
    }

    /// <summary>Applies the untapped-land permission while the granting source stays in play.</summary>
    [Fact]
    public void UntappedLandEffectAppliesWhileItsSourceIsOnTheBattlefield()
    {
        var source = Read("Land engine", "Enchantment", "Lands you control enter untapped.");
        var player = Player([source], [Land, Land]);
        player.Resolve(0);
        player.RevealTop();
        Assert.False(Assert.Single(player.Board, permanent => permanent.Land).Tapped);
        player.Remove(Assert.Single(player.Board, permanent => permanent.Card == source));
        player.RevealTop();
        Assert.Single(player.Board, permanent => permanent.Land && permanent.Tapped);
    }

    /// <summary>Lets Relic use a fresh legendary creature for mana after combat.</summary>
    [Fact]
    public void RelicUsesASummoningSickLegendAfterCombat()
    {
        var relic = Read("Relic of Legends", "Artifact",
            "{T}: Add one mana of any color.\nTap an untapped legendary creature you control: Add one mana of any color.") with
        { PermanentMana = new Mana(GoldfishMana.AnyColor, 1) };
        var legend = Read("Legend", "Legendary Creature", "");
        var spell = Read("Cadet", "Creature", "When this creature enters, you gain 2 life.", cost: "{U}{U}");
        var player = Player([relic], [spell, Blank]);
        player.Resolve(0);
        player.Board.Add(new GoldfishPlayer.Permanent(legend, -1, ((GoldfishGame)player.Driver).Turn, false, false, 1));

        player.TakeTurn();

        Assert.True(Assert.Single(player.Board, permanent => permanent.Card == legend).Tapped);
        Assert.Equal(42, ((GoldfishGame)player.Driver).Life);
    }

    /// <summary>Spends Ominous Seas' foreshadow counters to create the Kraken tokens.</summary>
    [Theory]
    [InlineData(7, false, 0)]
    [InlineData(7, true, 1)]
    [InlineData(8, false, 1)]
    [InlineData(16, false, 2)]
    public void OminousSeasSpendsForeshadowCountersForKrakenTokens(int draws, bool proliferate, int krakens)
    {
        var seas = Read("Ominous Seas", "Enchantment", """
            Whenever you draw a card, put a foreshadow counter on this enchantment.
            Remove eight foreshadow counters from this enchantment: Create an 8/8 blue Kraken creature token.
            Cycling {2} ({2}, Discard this card: Draw a card.)
            """, "{1}{U}");
        var player = Player([seas], Enumerable.Repeat(Blank, draws).ToArray(), open: false);
        player.Resolve(0);
        player.Open();
        player.Proliferate();
        player.Draw(draws);
        var enchantment = Assert.Single(player.Board);
        Assert.False(enchantment.Creature);
        Assert.Equal(0, enchantment.PowerCounters);
        Assert.Equal(0, enchantment.Charge);
        Assert.Equal(2, seas.CyclingCost?.Generic);

        if (proliferate)
        {
            player.Proliferate();
        }

        player.Policy.Activate();
        player.Policy.Activate();

        var tokens = player.Board.Where(permanent => permanent.Creature).ToArray();
        Assert.Equal(krakens, tokens.Length);
        Assert.All(tokens, token =>
        {
            Assert.Contains(token.Card.CreatureSubtypes, name => name.Equals("Kraken", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(ManaColor.Blue, token.Card.CreatureColors);
            Assert.Equal(8, GoldfishEffects.Power(player, token));
            Assert.Equal(8, GoldfishEffects.Toughness(player, token));
            Assert.False(player.Ready(token));
        });
    }

    /// <summary>Triggers Astrid Peth's explore only when a Clue or Food is sacrificed.</summary>
    [Theory]
    [InlineData("Clue", true)]
    [InlineData("Food", true)]
    [InlineData("Treasure", false)]
    public void AstridPeth_ExploresOnlyWhenSacrificingClueOrFood(string resource, bool explores)
    {
        var astrid = Read("Astrid Peth", "Legendary Creature",
            "Whenever Astrid Peth enters or attacks, create a Food token.\n"
            + "Brand-new Sky — Whenever you sacrifice a Clue or Food, Astrid Peth explores.", "{1}{W}");
        var player = Player([astrid], []);
        player.Resolve(0);
        var source = Assert.Single(player.Board);
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Food));
        player.FireAttackTriggers(source);
        Assert.Equal(2, player.ResourceTokenCount(GoldfishTokenType.Food));

        var type = Enum.Parse<GoldfishTokenType>(resource);
        if (type != GoldfishTokenType.Food)
        {
            player.MakeTokens(type, 1, tapped: true);
        }

        int top = player.TopCard;
        Assert.True(player.TrySacrificeTokens(type, 1));
        Assert.Equal(explores ? 1 : 0, source.PowerCounters);
        Assert.Equal(top, player.TopCard);
        Assert.Equal(GoldfishCardStatus.Full, astrid.ReadingStatus);
    }

    /// <summary>Checks each of Belladonna Took's first three token triggers for its distinct result.</summary>
    [Fact]
    public void BelladonnaTook_FirstThreeTokenEntriesHaveDistinctOutcomes()
    {
        var belladonna = Read("Belladonna Took", "Legendary Creature",
            "Whenever a token you control enters, you gain 1 life if this is the first time this ability has resolved this turn. "
            + "If it's the second time, draw a card. If it's the third time, put a +1/+1 counter on each creature you control.", "{1}{W}");
        var player = Player([belladonna], []);
        player.Resolve(0);
        var source = Assert.Single(player.Board);
        double life = player.Driver.Life;
        int cards = player.Hand.Count;

        player.MakeTokens(GoldfishTokenType.Food, 1);
        Assert.Equal(life + 1, player.Driver.Life);
        Assert.Equal(cards, player.Hand.Count);

        var token = GoldfishEffects.CreateToken(player, 1);
        Assert.Equal(cards + 1, player.Hand.Count);
        Assert.Equal(0, token.PowerCounters);

        player.MakeTokens(GoldfishTokenType.Clue, 2, tapped: true);
        Assert.Equal(life + 1, player.Driver.Life);
        Assert.Equal(cards + 1, player.Hand.Count);
        Assert.Equal(1, source.PowerCounters);
        Assert.Equal(1, token.PowerCounters);
        Assert.Equal(GoldfishCardStatus.Full, belladonna.ReadingStatus);
    }

    /// <summary>Resets Belladonna Took's token ordinal when the next seat takes its turn.</summary>
    [Fact]
    public void BelladonnaTook_TokenOnOpponentsTurnRestartsOrdinal()
    {
        var belladonna = Read("Belladonna Took", "Legendary Creature",
            "Whenever a token you control enters, you gain 1 life if this is the first time this ability has resolved this turn. "
            + "If it's the second time, draw a card. If it's the third time, put a +1/+1 counter on each creature you control.", "{1}{W}");
        var decks = TableTestDecks.Create();
        decks[0] = Deck([belladonna], [Blank, Land]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3], new GoldfishScript { KeepOpeningHand = true });
        game.Run(default, active =>
        {
            if (game.Turn is not (1 or 2))
            {
                return;
            }

            var owner = game.Seats[0];
            if (game.Turn == 1)
            {
                Assert.Equal(owner, active);
                owner.Player.Resolve(0);
            }
            else
            {
                Assert.NotEqual(owner, active);
            }

            double before = owner.Life;
            owner.Player.MakeTokens(GoldfishTokenType.Treasure, 1);
            Assert.Equal(before + 1, owner.Life);
        });
    }

    /// <summary>Adds loyalty only to planeswalkers with existing printed loyalty counters.</summary>
    [Theory]
    [InlineData("4", 4, 5)]
    [InlineData("X", 0, 0)]
    public void Proliferate_AddsOnlyExistingPrintedLoyalty(string printed, int initial, int after)
    {
        const string name = "Loyalty fixture";
        var walker = Assert.Single(GoldfishCardProfilerTests.Profile(new ScryfallCardData
        {
            Name = name,
            TypeLine = "Legendary Planeswalker",
            ManaCost = "{2}{U}",
            Loyalty = printed,
            Cmc = 3,
        }).Library, card => card.Name == name);
        var player = Player([walker], []);
        player.Resolve(0);
        var permanent = Assert.Single(player.Board);
        Assert.Equal(initial, permanent.LoyaltyCounters);

        player.Proliferate();

        Assert.Equal(after, permanent.LoyaltyCounters);
        Assert.Equal(0, permanent.PowerCounters);
        Assert.False(permanent.Creature);
    }

    /// <summary>Restricts Ral's discount to generic instant and sorcery costs.</summary>
    [Theory]
    [InlineData("Instant", 1)]
    [InlineData("Sorcery", 1)]
    [InlineData("Creature", 2)]
    [InlineData("Artifact", 2)]
    [InlineData("Enchantment", 2)]
    [InlineData("Planeswalker", 2)]
    public void RalMonsoonMage_ReducesOnlyInstantAndSorceryGenericCosts(string type, int generic)
    {
        const string ralName = "Ral, Monsoon Mage // Ral, Leyline Prodigy";
        var ral = Assert.Single(GoldfishCardProfilerTests.Profile(new ScryfallCardData
        {
            Name = ralName,
            TypeLine = "Legendary Creature // Legendary Planeswalker",
            Cmc = 2,
            CardFaces =
            [
                new ScryfallFaceData
                {
                    Name = "Ral, Monsoon Mage",
                    TypeLine = "Legendary Creature",
                    ManaCost = "{1}{R}",
                    OracleText = "Instant and sorcery spells you cast cost {1} less to cast.\n"
                        + "Whenever you cast an instant or sorcery spell during your turn, flip a coin. If you lose the flip, Ral deals 1 damage to you. "
                        + "If you win the flip, you may exile Ral. If you do, return him to the battlefield transformed under his owner's control.",
                },
                new ScryfallFaceData
                {
                    Name = "Ral, Leyline Prodigy",
                    TypeLine = "Legendary Planeswalker",
                    OracleText = "Ral enters with an additional loyalty counter on him for each instant and sorcery spell you've cast this turn.\n"
                        + "+1: Until your next turn, instant and sorcery spells you cast cost {1} less to cast.",
                },
            ],
        }).Library, card => card.Name == ralName);
        var spell = Read("Cost fixture", type, "", "{2}{U}");
        var player = Player([ral], [spell]);
        int spellId = player.Library.ToArray().Single(id => player.Card(id).Name == spell.Name);
        Assert.Equal(2, player.CostToPay(spellId, out _).Generic);

        player.Resolve(0);
        var cost = player.CostToPay(spellId, out _);
        Assert.Equal(generic, cost.Generic);
        Assert.Equal(spell.CastingCost.Symbols, cost.Symbols);
        Assert.Equal(GoldfishCardStatus.Partial, ral.ReadingStatus);

        player.Remove(Assert.Single(player.Board));
        Assert.Equal(2, player.CostToPay(spellId, out _).Generic);
    }

    /// <summary>Counts the Third Doctor's noncreature tokens without counting creature tokens.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThirdDoctor_CountsOnlyNoncreatureTokens(bool animated)
    {
        var doctor = Read("The Third Doctor", "Legendary Creature",
            "Trample\nThe Third Doctor gets +1/+1 for each noncreature token you control.\n"
            + "When The Third Doctor enters, create your choice of a Clue token, a Food token, or a Treasure token.", "{2}{G}{U}", power: "2");
        var player = Player([doctor], []);
        player.Resolve(0);
        var permanent = Assert.Single(player.Board);
        Assert.Equal(1, player.ResourceTokenCount(GoldfishTokenType.Treasure));
        Assert.Equal(GoldfishCardStatus.Full, doctor.ReadingStatus);

        player.MakeTokens(GoldfishTokenType.Food, 1, tapped: animated);
        player.MakeTokens(GoldfishTokenType.Clue, 1);
        GoldfishEffects.CreateToken(player, 1);
        if (animated)
        {
            var resource = Assert.Single(player.Board, item => item.ResourceToken == GoldfishTokenType.Food);
            Assert.True(resource.Tapped);
            Assert.Equal(5, GoldfishEffects.Power(player, permanent));
            resource.AnimatedBasePower = 4;
        }

        Assert.Equal(animated ? 4 : 5, GoldfishEffects.Power(player, permanent));
        Assert.Equal(animated ? 4 : 5, GoldfishEffects.Toughness(player, permanent));

        var boardStats = new GoldfishEffects.BoardStats(player);
        Assert.Equal(animated ? 4 : 5, boardStats.Power(permanent));
        Assert.Equal(animated ? 4 : 5, boardStats.Toughness(permanent));
    }

    /// <summary>Uses the Third Doctor's Food mode at low life or Clue mode with an empty hand.</summary>
    [Theory]
    [InlineData(3, true)]
    [InlineData(40, false)]
    public void ThirdDoctor_ChoosesFoodAtLowLifeOrClueWithEmptyHand(int life, bool food)
    {
        var doctor = Read("The Third Doctor", "Legendary Creature",
            "When The Third Doctor enters, create your choice of a Clue token, a Food token, or a Treasure token.", "{2}{G}{U}");
        var player = Player([doctor], []);
        player.Hand.Clear();
        player.Mana.Float(new Mana(ManaColor.Colorless, 2));
        player.Driver.ChangeLife(life - player.Driver.Life, checkForLoss: true);
        player.Resolve(0);

        Assert.Equal(1, player.ResourceTokenCount(food ? GoldfishTokenType.Food : GoldfishTokenType.Clue));
        Assert.Equal(1, player.NoncreatureTokenCount());
    }

    /// <summary>Lets Rosie Cotton add counters to other creatures for artifact and creature tokens.</summary>
    [Fact]
    public void RosieCotton_CreatureAndArtifactTokensPutCountersOnOtherCreatures()
    {
        var rosie = Read("Rosie Cotton of South Lane", "Legendary Creature",
            "When Rosie Cotton enters, create a Food token.\nWhenever you create a token, put a +1/+1 counter on target creature you control other than Rosie Cotton.",
            "{2}{W}");
        var player = Player([rosie], []);
        player.Resolve(0);
        var source = Assert.Single(player.Board);
        Assert.Equal(1, player.TokenCount(GoldfishTokenType.Food));
        Assert.Equal(0, source.PowerCounters);

        var token = GoldfishEffects.CreateToken(player, 1);
        player.MakeTokens(GoldfishTokenType.Clue, 2);

        Assert.Equal(3, token.PowerCounters);
        Assert.Equal(0, source.PowerCounters);
    }

    /// <summary>Creates Clues through investigate and limits the number used to grow Tracker.</summary>
    [Fact]
    public void InvestigateCreatesCluesAndTrackerGainsCountersUpToTheActivationLimit()
    {
        var tracker = Read("Tireless Tracker", "Creature — Human Scout",
            "Whenever a land you control enters, investigate.\nWhenever you sacrifice a Clue, put a +1/+1 counter on this creature.");
        var player = Player([tracker], Enumerable.Repeat(Blank, 7).ToArray());
        player.Resolve(0);
        for (int i = 0; i < 6; i++)
        {
            player.Fire(Trigger.Landfall);
        }
        player.Mana.Float(new Mana(ManaColor.Green, 12));

        player.UseClues();

        Assert.Equal(1, player.Clues);
        Assert.Equal(5, player.Hand.Count);
        Assert.Equal(5, Assert.Single(player.Board).PowerCounters);
    }

    /// <summary>Proliferates and doubles existing counters while preserving a token's printed base power.</summary>
    [Fact]
    public void ProliferateDoublesExistingCountersButNotATokensBasePower()
    {
        var doubleCounters = Read("Counter engine", "Enchantment", "If you would proliferate, proliferate twice instead.");
        var spell = Read("Counter spell", "Sorcery", "Draw a card, then proliferate.");
        var ship = Read("Ship", "Artifact — Spacecraft", "Station");
        var player = Player([doubleCounters, spell], [ship, Blank]);
        player.Resolve(0);
        player.Draw(1);
        player.Cast(Assert.Single(player.Hand), free: true);
        var source = Assert.Single(player.Board, permanent => permanent.Card == ship);
        player.AddCharge(source, 1);
        var creature = GoldfishEffects.CreateToken(player, 1);
        GoldfishEffects.AddPowerCounters(player, creature, 1);
        var plain = GoldfishEffects.CreateToken(player, 2);
        ((GoldfishGame)player.Driver).Rivals[0].Poison = 1;

        player.Resolve(1);

        Assert.Equal(3, source.Charge);
        Assert.Equal(3, creature.PowerCounters);
        Assert.Equal(2, plain.Power);
        Assert.Equal(0, plain.PowerCounters);
        Assert.Equal(3, ((GoldfishGame)player.Driver).Rivals[0].Poison);
        Assert.Equal(0, ((GoldfishGame)player.Driver).Rivals[1].Poison);
    }

    /// <summary>Uses creature colors and generic convoke payments while preserving ready attackers.</summary>
    [Fact]
    public void ConvokeSpendsCreatureColorAndGenericWithoutTappingReadyAttackers()
    {
        var spell = Read("Convoke spell", "Creature", "Convoke", cost: "{1}{G}");
        var helper = Read("Helper", "Creature", "", cost: "{G}");
        var player = Player([spell], []);
        var attacker = AddReady(player, helper);
        var sick = new GoldfishPlayer.Permanent(helper, -1, ((GoldfishGame)player.Driver).Turn, false, false, 1);
        player.Board.Add(sick);
        var colorless = GoldfishEffects.CreateToken(player, 1);

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());

        Assert.False(attacker.Tapped);
        Assert.True(sick.Tapped);
        Assert.True(colorless.Tapped);
        Assert.Single(player.Board, permanent => permanent.Card == spell);
    }

    /// <summary>Recognizes the kicker rider while casting the spell without kicker.</summary>
    [Theory]
    [InlineData("Kicker")]
    [InlineData("Multikicker")]
    public void KickerReadsTheRiderAndCastsUnkicked(string keyword)
    {
        var spell = Read("Kicked spell", "Sorcery", keyword + " {2}\nDraw a card. If this spell was kicked, draw two cards.");
        var player = Player([spell], [Blank, Blank, Blank]);

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());

        Assert.All(spell.Lines, line => Assert.Equal(GoldfishLineStatus.Read, line.Status));
        Assert.Single(player.Hand);
    }

    /// <summary>Uses available leftover mana to cycle a high-cost card.</summary>
    [Fact]
    public void CyclingSpendsLeftoverManaOnAHighCostCard()
    {
        var expensive = Read("Expensive card", "Creature", "Cycling {2}", cost: "{8}");
        var player = Player([Blank], [expensive, Blank]);
        player.Draw(1);
        player.Mana.Float(new Mana(ManaColor.Blue, 2));

        player.Policy.Cycle(usedLandDrop: false);

        Assert.Equal(Blank.Name, player.Card(Assert.Single(player.Hand)).Name);
        Assert.Equal(0, player.Mana.Available);
    }

    /// <summary>Takes a land on explore or adds a counter and keeps the selected card on top.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExploreTakesALandOrAddsACounterAndLeavesTheCardOnTop(bool land)
    {
        var explorer = Read("Explorer", "Creature", "When this creature enters, it explores.");
        var player = Player([explorer], [land ? Land : Blank]);
        int libraryBefore = player.Library.Length;

        player.Resolve(0);

        Assert.Equal(land ? 1 : 0, player.Hand.Count);
        Assert.Equal(libraryBefore - (land ? 1 : 0), player.Library.Length);
        Assert.Equal(land ? 0 : 1, Assert.Single(player.Board).PowerCounters);
    }

    /// <summary>Uses the free-cast decision during discover and bottoms skipped cards.</summary>
    [Fact]
    public void DiscoverUsesTheFreeCastPolicyAndBottomsSkippedCards()
    {
        var ship = Read("U.S.S. Discovery, at Black Alert", "Legendary Artifact — Spacecraft",
            "Whenever U.S.S. Discovery enters or attacks, discover 5.\nStation\n6+ | Flying", "{3}{G}{G}", "5");
        Assert.Equal(Trigger.EntersOrAttacks, Assert.Single(ship.Effects).Trigger);
        var eligible = Read("Find", "Sorcery", "You gain 3 life.", "{2}{G}");
        var declined = Spell("Held answer", 2) with { IsInstantSpeed = true, Answers = Answer.Counterspell };
        foreach (GoldfishCard card in new[] { eligible, declined })
        {
            GoldfishPlayer player = Player([ship], [Land, Spell("Too expensive", 6), card, Blank]);
            player.Resolve(0);
            Assert.Equal(card == eligible ? 43 : 40, ((GoldfishGame)player.Driver).Life);
            Assert.Equal(card == declined, player.Hand.Contains(10));
            int[] expected = [9, 8];
            PodRules.Stream(1, 0, 0).Shuffle(expected.AsSpan());
            Assert.Equal(expected, player.Library[..2].ToArray());
        }
    }

    /// <summary>Updates land-name-scaled power from the live board and permits the extra land play.</summary>
    [Theory]
    [InlineData("The Traveler", "Strange new worlds — The Traveler's power is equal to the number of differently named lands you control.")]
    [InlineData("Captain Pike, Fullness of Time", "Strange new worlds — Captain Pike's power and toughness are each equal to the number of differently named lands you control.")]
    [InlineData("Lt. Arex, Ever-Adapting", "Lt. Arex's power and toughness are each equal to the number of differently named lands you control.")]
    public void LandNamePowerUpdatesLiveAndExplorationPlaysAnExtraLand(string name, string wording)
    {
        var traveler = Read(name, "Legendary Creature — Scout", "Reach, vigilance\n" + wording, "{G}{U}", "*");
        Assert.Equal(GoldfishLineStatus.Read, Assert.Single(traveler.Lines, line => line.Text == wording).Status);
        GoldfishPlayer player = Player([traveler, Exploration], [Blank, Land, Land, Land with { Name = "Island" }]);
        player.Resolve(0);
        player.Resolve(1);
        player.Hand.AddRange([10, 11]);
        var source = player.Board[0];
        Assert.Equal(0, GoldfishEffects.Power(player, source));
        player.TakeTurn();
        Assert.Equal(2, player.Board.Count(permanent => permanent.Land));
        Assert.Equal(1, GoldfishEffects.Power(player, source));
        player.Hand.Clear();
        player.Hand.Add(12);
        player.TakeTurn();
        Assert.Equal(2, GoldfishEffects.Power(player, source));
    }

    /// <summary>Distinguishes creature and Spacecraft cast events for their respective listeners.</summary>
    [Fact]
    public void CastTriggersDistinguishCreaturesAndSpacecraft()
    {
        var listener = Read("Cast listener", "Enchantment",
            "Whenever you cast a creature spell, you gain 1 life.\nWhenever you cast a creature or Spacecraft spell, you gain 2 life.");
        var creature = Read("Vanilla", "Creature", "");
        var spacecraft = Read("Ship", "Artifact — Spacecraft", "Station");
        GoldfishPlayer player = Player([listener], [creature, spacecraft, Blank]);
        player.Resolve(0);
        player.Cast(8, free: true);
        player.Cast(9, free: true);
        player.Cast(10, free: true);
        Assert.Equal(45, ((GoldfishGame)player.Driver).Life);
    }

    /// <summary>Requires the correct charge tier before enabling the additional land play.</summary>
    [Fact]
    public void AdditionalLandRequiresItsStationTier()
    {
        var spacecraft = Read("Land ship", "Artifact — Spacecraft",
            "Station\n3+ | You may play an additional land on each of your turns.");
        var deck = Deck([spacecraft], [Land, Land, Land]);
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true };
        var player = new GoldfishGame(deck, null, 1, 0, null, script).Player!;
        player.Open();
        player.Resolve(0);
        var permanent = Assert.Single(player.Board);
        permanent.Charge = 2;

        player.TakeTurn();
        Assert.Single(player.Board, item => item.Land);

        permanent.Charge = 3;
        player.TakeTurn();
        Assert.Equal(3, player.Board.Count(item => item.Land));
    }

    /// <summary>Preserves meaningful costs and return instructions when removing neutral wording.</summary>
    [Theory]
    [InlineData("Scry 1.", GoldfishCardStatus.Full)]
    [InlineData("Surveil 2.", GoldfishCardStatus.Full)]
    [InlineData("Draw a card, then surveil 2.", GoldfishCardStatus.Full)]
    [InlineData("Look at the top three cards of your library and put them back in any order.", GoldfishCardStatus.Full)]
    [InlineData("You have no maximum hand size.", GoldfishCardStatus.Full)]
    [InlineData("If you search your library this way, shuffle.", GoldfishCardStatus.Full)]
    [InlineData("Its controller draws a card.", GoldfishCardStatus.Full)]
    [InlineData("That player gains 2 life.", GoldfishCardStatus.Full)]
    [InlineData("An opponent creates a Treasure token.", GoldfishCardStatus.Full)]
    [InlineData("Draw three cards, then put two cards from your hand on top of your library in any order.", GoldfishCardStatus.Partial)]
    [InlineData("As this land enters, you may pay 2 life. If you don't, it enters tapped.", GoldfishCardStatus.None)]
    public void NeutralWordingDoesNotHideCostsOrReturningCards(string text, GoldfishCardStatus expected)
    {
        Assert.Equal(expected, Read("Fixture", "Enchantment", text).ReadingStatus);
    }

    /// <summary>Leaves Talisman damage unread and reads the shock land payment that the simulator plays.</summary>
    [Fact]
    public void TalismanDamageStaysUnreadAndShockLandPaymentIsRead()
    {
        var talisman = GoldfishCardProfilerTests.Card("Talisman of Progress", "Artifact",
            "{T}: Add {C}.\n{T}: Add {W} or {U}. Talisman of Progress deals 1 damage to you.", "{2}", 2)
            with
        {
            ProducedMana = ["C", "W", "U"],
        };
        var shock = GoldfishCardProfilerTests.Card("Hallowed Fountain", "Land — Plains Island",
            "As this land enters, you may pay 2 life. If you don't, it enters tapped.");
        var deck = GoldfishCardProfilerTests.Profile(talisman, shock);

        Assert.Contains(deck.Library[0].Lines, line => line.Status != GoldfishLineStatus.Read && line.Text.Contains("damage to you"));
        Assert.Contains(deck.Library[1].Lines, line => line.Status == GoldfishLineStatus.Read && line.Text.Contains("pay 2 life"));
        Assert.DoesNotContain(deck.Coverage.PartialCards, card => card.Name == shock.Name);
        Assert.DoesNotContain(deck.Coverage.NoneCards, card => card.Name == shock.Name);
    }

    /// <summary>Recognizes neutral Oracle riders and Partner without marking substantive clauses read.</summary>
    [Theory]
    [InlineData("Ponder", "Sorcery", "Look at the top three cards of your library, then put them back in any order. You may shuffle. Draw a card.")]
    [InlineData("Wrath of God", "Sorcery", "Destroy all creatures. They can't be regenerated.")]
    [InlineData("Partner creature", "Creature", "Partner")]
    [InlineData("Named partner creature", "Creature", "Partner with Toothy, Imaginary Friend")]
    public void ReadsNeutralRidersAndPartner(string name, string type, string wording)
    {
        Assert.Equal(GoldfishCardStatus.Full, Read(name, type, wording).ReadingStatus);
    }

    /// <summary>Skips an unusable charge activation and picks the ship closest to a useful tier.</summary>
    [Theory]
    [InlineData("Warp Core", "{1}, {T}: Put two charge counters on target Spacecraft. Activate only as a sorcery.")]
    [InlineData("Jefferies Tube", "{2}, {T}: Put two charge counters on target artifact.")]
    public void ChargeActivationsSkipWithoutAnEligibleShipAndChooseNearestTier(string name, string oracle)
    {
        var artifact = Read(name, "Artifact", oracle);
        var near = Read("Near", "Artifact — Spacecraft", "Station\n2+ | Flying", power: "2");
        var far = Read("Far", "Artifact — Spacecraft", "Station\n4+ | Flying", power: "3");
        var player = Player([artifact], []);
        player.Resolve(0);
        player.Mana.Float(new Mana(ManaColor.White, 2));

        player.Policy.Activate();

        Assert.Equal(2, player.Mana.Available);
        Assert.False(player.Board[0].Tapped);
        Add(player, far);
        Add(player, near);

        player.Policy.Activate();

        Assert.Equal(0, player.Board[1].Charge);
        Assert.Equal(2, player.Board[2].Charge);
        Assert.True(player.Board[0].Tapped);
    }

    /// <summary>Uses matched slot order when two charge targets are otherwise tied.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void ChooseChargeTarget_EqualShips_UsesSlotOrderInMatchedGames(bool matched, int expectedId)
    {
        var first = Read("Zeta", "Artifact — Spacecraft", "Station\n2+ | Flying", power: "2");
        var second = first with { Name = "Alpha" };
        var deck = Deck([first, second], []) with { BreakTiesBySlot = matched };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics()).Player!;
        player.Resolve(0);
        player.Resolve(1);

        var target = Assert.IsType<GoldfishPlayer.Permanent>(GoldfishStation.ChooseChargeTarget(player));
        Assert.Equal(expectedId, target.Id);
    }

    /// <summary>Chooses a valid Spacecraft for a triggered charge effect.</summary>
    [Fact]
    public void TriggeredChargePicksAnEligibleShip()
    {
        var source = Read("Charge source", "Artifact", "When this artifact enters, put two charge counters on target artifact.");
        var ship = Read("Ship", "Artifact — Spacecraft", "Station\n2+ | Flying", power: "2");
        var player = Player([source, ship], []);
        player.Resolve(1);
        player.Resolve(0);

        Assert.Equal(2, player.Board[0].Charge);
    }

    /// <summary>Keeps Data's growth counters after the draw trigger resolves.</summary>
    [Fact]
    public void DrawGrowsDataPermanently()
    {
        var data = Read("Data, New Life", "Legendary Artifact Creature",
            "Whenever you draw a card, put a +1/+1 counter on Data.");
        var player = Player([data], [Blank]);
        player.Resolve(0);

        player.Draw(1);

        Assert.Equal(2, Assert.Single(player.Board).Power);
    }

    /// <summary>Fires landfall for the land placement without consuming the regular land play.</summary>
    [Fact]
    public void DrawFollowedByLandPlacementFiresLandfallAndLeavesNormalLandPlay()
    {
        var source = Read("Land source", "Creature", "When this creature enters, draw a card, then you may put up to two land cards from your hand onto the battlefield tapped.");
        var listener = Read("Landfall listener", "Creature", "Landfall — Whenever a land you control enters, put a +1/+1 counter on this creature.");
        var player = Player([source, listener], [Land, Land, Land]);
        player.Resolve(1);
        player.Draw(2);

        player.Resolve(0);

        Assert.Equal(2, player.Board.Count(permanent => permanent.Land && permanent.Tapped));
        Assert.Equal(3, player.Board[0].Power);
        Assert.True(player.Policy.PlayLand());
        Assert.Equal(4, player.Board[0].Power);
    }

    /// <summary>Pays once for the activation that draws and places a land.</summary>
    [Fact]
    public void ActivatedDrawAndLandPlacementPayOnlyOnce()
    {
        var source = Read("Land engine", "Artifact", "{1}: Draw a card. You may put a land card from your hand onto the battlefield tapped.");
        var player = Player([source], [Land]);
        player.Resolve(0);
        player.Mana.Float(new Mana(ManaColor.White, 1));

        player.Policy.Activate();

        Assert.Empty(player.Hand);
        Assert.True(Assert.Single(player.Board, permanent => permanent.Land).Tapped);
        Assert.Equal(0, player.Mana.Available);
    }

    /// <summary>Prefers using an equivalent land from the top of the library before one in hand.</summary>
    [Fact]
    public void LandPlayPrefersTheTopOfTheLibraryToAnEquivalentLandInHand()
    {
        var augur = Read("Augur of Autumn", "Creature — Human Druid",
            "You may look at the top card of your library any time.\nYou may play lands from the top of your library.");
        var player = Player([augur], [Land, Land]);
        player.Resolve(0);
        player.Draw(1);
        int handLand = Assert.Single(player.Hand);

        Assert.True(player.Policy.PlayLand());

        Assert.Equal(handLand, Assert.Single(player.Hand));
        Assert.NotEqual(handLand, Assert.Single(player.Board, permanent => permanent.Land).Id);
        Assert.All(augur.Lines, line => Assert.Equal(GoldfishLineStatus.Read, line.Status));
    }

    /// <summary>Counts both double-strike damage steps toward commander damage, lifelink, and damage triggers.</summary>
    [Fact]
    public void DoubleStrikeDealsCommanderDamageAndFiresDamageAndLifelinkTriggersTwice()
    {
        var attacker = Read("Double-striking commander", "Creature", "Double strike, lifelink\nWhenever this creature deals combat damage to a player, draw a card.", power: "3");
        var listener = Read("Life listener", "Enchantment", "Whenever you gain life, draw a card.");
        var player = Player([attacker, listener], [Blank, Blank, Blank, Blank]);
        AddReady(player, attacker, id: 0);
        player.Resolve(1);
        ((GoldfishGame)player.Driver).Rivals[0].Life = 39;

        GoldfishCombat.Attack(player);

        Assert.Equal(33, ((GoldfishGame)player.Driver).Rivals[0].Life);
        Assert.Equal(6, ((GoldfishGame)player.Driver).Rivals[0].CommanderDamage[0]);
        Assert.Equal(46, ((GoldfishGame)player.Driver).Life);
        Assert.Equal(4, player.Hand.Count);
        Assert.Equal(2, attacker.Effects.Count(effect => effect.Kind is EffectKind.DoubleStrike or EffectKind.Lifelink));
    }

    /// <summary>Eliminates opponents through poison and considers lethal poison when assigning attacks.</summary>
    [Theory]
    [InlineData("Infect", 10, 40)]
    [InlineData("Toxic 2", 2, 38)]
    public void PoisonBeatsEachRivalAndAttackAssignmentsCountLethalPoison(string keyword, int power, int lifeAfter)
    {
        var attacker = Read("Poison attacker", "Creature", keyword, power: power.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var player = Player([attacker], []);
        foreach (var rival in ((GoldfishGame)player.Driver).Rivals)
        {
            rival.Poison = keyword == "Infect" ? 0 : 8;
            AddReady(player, attacker);
        }

        GoldfishCombat.Attack(player);

        Assert.All(((GoldfishGame)player.Driver).Rivals, rival =>
        {
            Assert.Equal(10, rival.Poison);
            Assert.Equal(lifeAfter, rival.Life);
            Assert.False(rival.Alive);
        });
        Assert.Equal(GoldfishStatistics.Outcome.Combat, ((GoldfishGame)player.Driver).Result);
    }

    /// <summary>Applies station-tier prowess to noncreature casts and clears temporary power at cleanup.</summary>
    [Fact]
    public void StationTierProwessCountsNoncreatureCastsAndResetsAtEndOfTurn()
    {
        var ship = Read("Prowess ship", "Artifact — Spacecraft", "Station\n3+ | Prowess", power: "2");
        var noncreature = Read("Noncreature spell", "Artifact", "");
        var player = Player([ship, noncreature], []);
        var source = AddReady(player, ship, id: 0);
        player.TakeFromOrigin(1);
        Assert.Equal(2, GoldfishEffects.Power(player, source));

        source.Charge = 3;
        player.TakeFromOrigin(1);
        player.TakeFromOrigin(1);
        Assert.Equal(4, GoldfishEffects.Power(player, source));

        player.TakeTurn();
        Assert.Equal(2, GoldfishEffects.Power(player, source));
    }

    /// <summary>Chooses the lone exalted attack only when it can deliver lethal damage.</summary>
    [Theory]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public void ExaltedOnlyChoosesALoneAttackerWhenLethal(int rivalLife, bool lone)
    {
        var exalted = Read("Exalted attacker", "Creature", "Exalted", power: "2");
        var ally = Read("Ally", "Creature", "", power: lone ? "0" : "1");
        var player = Player([exalted, ally], []);
        AddReady(player, exalted);
        var other = AddReady(player, ally);
        ((GoldfishGame)player.Driver).Rivals[0].Life = rivalLife;

        GoldfishCombat.Attack(player);

        Assert.Equal(!lone, other.Tapped);
        Assert.Equal(lone ? 0 : 1, ((GoldfishGame)player.Driver).Rivals[0].Life);
    }

    /// <summary>Keeps the wider attack when it can eliminate multiple rivals.</summary>
    [Fact]
    public void ExaltedKeepsWideAttackWhenItCanDefeatMultipleRivals()
    {
        var exalted = Read("Exalted attacker", "Creature", "Exalted", power: "3");
        var ally = Read("Ally", "Creature", "", power: "3");
        var player = Player([exalted, ally], []);
        AddReady(player, exalted);
        var other = AddReady(player, ally);
        ((GoldfishGame)player.Driver).Rivals[0].Life = 3;
        ((GoldfishGame)player.Driver).Rivals[1].Life = 3;
        ((GoldfishGame)player.Driver).Rivals[2].Life = 40;

        GoldfishCombat.Attack(player);

        Assert.True(other.Tapped);
        Assert.Equal(0, ((GoldfishGame)player.Driver).Rivals[0].Life);
        Assert.Equal(0, ((GoldfishGame)player.Driver).Rivals[1].Life);
    }

    /// <summary>Boosts the other attackers with battle cry and removes mobilized tokens without death triggers.</summary>
    [Fact]
    public void BattleCryBuffsOtherAttackersAndMobilizedTokensVanishWithoutDeathTriggers()
    {
        var leader = Read("Mobilizing leader", "Creature", "Battle cry, mobilize 2");
        var ally = Read("Death listener", "Creature", "Whenever another creature you control dies, each opponent loses 1 life.");
        var player = Player([leader, ally], []);
        AddReady(player, leader, id: 0);
        AddReady(player, ally, id: 1);
        ((GoldfishGame)player.Driver).Rivals[0].Life = 39;
        player.CommanderInPlay[0] = player.CommanderInPlay[1] = true;

        player.TakeTurn();

        Assert.Equal(32, ((GoldfishGame)player.Driver).Rivals[0].Life);
        Assert.Equal(2, player.Board.Count);
    }

    /// <summary>Creates Afterlife tokens with evasion when the ability's own source dies.</summary>
    [Fact]
    public void AfterlifeCreatesEvasiveTokensOnlyWhenTheSourceDies()
    {
        var source = Read("Afterlife creature", "Creature", "Afterlife 2");
        var player = Player([source], []);
        player.Resolve(0);
        var another = AddReady(player, Read("Other creature", "Creature", ""));

        player.Remove(another);
        Assert.Single(player.Board);
        player.Remove(Assert.Single(player.Board));

        Assert.Equal(2, player.Board.Count);
        Assert.All(player.Board, creature =>
        {
            Assert.Equal(1, creature.Power);
            Assert.True(creature.Card.IsEvasive);
        });
    }

    /// <summary>Chooses the Fabricate token mode when an ally or entry payoff benefits.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void FabricateChoosesTokensWithAnAllyOrAnEntryPayoff(bool ally, bool payoff)
    {
        var source = Read("Fabricate creature", "Creature", "Fabricate 2");
        var warden = Read("Soul Warden", "Creature — Human Cleric", "Whenever another creature enters, you gain 1 life.");
        var enchantment = Read("Entry payoff", "Enchantment", "Whenever a creature you control enters, you gain 1 life.");
        var player = Player([source, enchantment], []);
        if (ally)
        {
            AddReady(player, warden);
        }

        if (payoff)
        {
            player.Resolve(1);
        }

        player.Resolve(0);

        var fabricated = Assert.Single(player.Board, permanent => permanent.Id == 0);
        Assert.Equal(ally || payoff ? 1 : 3, fabricated.Power);
        Assert.Equal(ally || payoff ? 2 : 0, player.Board.Count(permanent => permanent.Card.Name == "Creature token"));
    }

    /// <summary>Creates station-tier Myriad copies for other rivals and removes them without death events.</summary>
    [Fact]
    public void StationTierMyriadCopiesAttackTheOtherRivalsAndVanishWithoutDeaths()
    {
        var ship = Read("Myriad ship", "Artifact — Spacecraft", "Station\n3+ | Myriad", power: "2");
        var listener = Read("Death listener", "Enchantment", "Whenever a creature you control dies, each opponent loses 1 life.");
        var player = Player([ship, listener], []);
        var original = AddReady(player, ship, id: 0);
        original.Charge = 3;
        original.Power = 3;
        player.Resolve(1);
        ((GoldfishGame)player.Driver).Rivals[0].Life = 39;

        GoldfishCombat.Attack(player);

        Assert.Equal(36, ((GoldfishGame)player.Driver).Rivals[0].Life);
        Assert.All(((GoldfishGame)player.Driver).Rivals.Skip(1), rival =>
        {
            Assert.Equal(38, rival.Life);
            Assert.Equal(0, rival.CommanderDamage[0]);
        });
        Assert.Equal(2, player.Board.Count);
    }

    /// <summary>Uses the hand land drop when exile contains no playable land.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlayLandUsesHandWhenExileHasNoLand(bool exileNonland)
    {
        var commander = Read("Captain", "Legendary Creature", "");
        var ship = FirstChargeExileShip();
        var nonland = Read("Cadet", "Creature", "");
        var player = Player([commander], [ship, Land, nonland]);
        player.Draw(1);
        Assert.True(player.Cast(Assert.Single(player.Hand), free: true));
        var source = Assert.Single(player.Board);
        player.Draw(1);
        int landId = Assert.Single(player.Hand);

        if (exileNonland)
        {
            player.AddCharge(source, 1);
            Assert.Equal(nonland, player.Card(Assert.Single(player.PlayableExile)));
        }
        else
        {
            Assert.Empty(player.PlayableExile);
        }

        Assert.True(player.Policy.PlayLand());
        Assert.DoesNotContain(player.Board, permanent => permanent.Id == 0);
        Assert.Single(player.Board, permanent => permanent.Id == landId && permanent.Land);
    }

    /// <summary>Completes proliferate even when a first-charge effect creates a token.</summary>
    [Fact]
    public void ProliferateFinishesWhenFirstChargeCreatesAToken()
    {
        var ship = Read("Token ship", "Artifact — Spacecraft", "Station") with
        {
            Effects = [new Effect(EffectKind.Tokens, Trigger.FirstCharge, 1, TokenPower: 1)],
        };
        var player = Player([FirstChargeExileShip()], [ship]);
        player.Resolve(0);
        var source = AddReady(player, ship);
        source.Charge = 1;

        player.Proliferate();

        Assert.Equal(2, source.Charge);
        Assert.Single(player.Board, permanent => permanent.Creature);
    }

    /// <summary>Adds floating mana for Lotus Cobra landfall and creates no artifact token.</summary>
    [Fact]
    public void Landfall_ManaCobra_FloatsManaWithoutCreatingTreasure()
    {
        GoldfishCard cobra = Read("Lotus Cobra", "Creature — Snake",
            "Landfall — Whenever a land you control enters, add one mana of any color.", "{1}{G}");
        GoldfishPlayer player = Player([Blank], [cobra]);
        AddReady(player, cobra);

        player.Fire(Trigger.Landfall);

        Assert.Equal(GoldfishCardStatus.Full, cobra.ReadingStatus);
        Assert.Equal(1, player.Mana.Available);
        Assert.Equal(0, player.TokenCount(GoldfishTokenType.Treasure));
        player.Mana.ClearFloating();
        Assert.Equal(0, player.Mana.Available);
    }

    /// <summary>Chooses the Treasure mode for Tireless Provisioner's landfall.</summary>
    [Fact]
    public void Landfall_Provisioner_PilotChoosesOneTreasure()
    {
        GoldfishCard provisioner = Read("Tireless Provisioner", "Creature — Elf Scout",
            "Landfall — Whenever a land you control enters, create a Food token or a Treasure token.", "{2}{G}");
        GoldfishPlayer player = Player([Blank], [provisioner]);
        AddReady(player, provisioner);

        player.Fire(Trigger.Landfall);

        Assert.Equal(GoldfishCardStatus.Full, provisioner.ReadingStatus);
        Assert.Equal(1, player.TokenCount(GoldfishTokenType.Treasure));
        Assert.Equal(0, player.TokenCount(GoldfishTokenType.Food));
    }

    /// <summary>Draws after Spock's reveal only when the revealed spell remains in the library.</summary>
    [Theory]
    [InlineData("{1}", 42, false)]
    [InlineData("{2}", 41, true)]
    public void RevealTop_SpockWithOneLand_OnlyDrawsIfSpellStaysInLibrary(string manaCost, int life, bool inHand)
    {
        GoldfishCard watcher = Read("Draw watcher", "Enchantment", "Whenever you draw a card, you gain 1 life.");
        GoldfishCard spell = Read("Life spell", "Sorcery", "You gain 2 life.", manaCost);
        GoldfishPlayer player = Player([Blank], [Land, spell, watcher]);
        AddReady(player, watcher);
        player.RevealTop();

        player.RevealTop();

        Assert.Equal(life, player.Driver.Life);
        Assert.Equal(inHand, player.Hand.Any(id => player.Card(id) == spell));
    }

    /// <summary>Lets Sarah Jane create one Clue per turn from historic casts.</summary>
    [Fact]
    public void HistoricSpells_SarahJane_MakesOneClueEachTurn()
    {
        GoldfishCard sarah = Read("Sarah Jane Smith", "Legendary Creature — Human Detective",
            "Whenever you cast a historic spell, investigate. This ability triggers only once each turn.");
        GoldfishCard ordinary = Read("Ordinary creature", "Creature — Human", "");
        GoldfishCard artifact = Read("Test artifact", "Artifact", "");
        GoldfishCard saga = Read("Test Saga", "Enchantment — Saga", "");
        GoldfishCard legend = Read("Test legend", "Legendary Creature — Human", "");
        GoldfishDeck deck = Deck([sarah], [ordinary, artifact, saga, legend]);
        GoldfishDeck rival = Deck([Blank], [Land]);
        var game = new TableGame([rival, rival, deck, rival], 7, 0, [2, 0, 3, 1],
            new GoldfishScript { KeepOpeningHand = true });

        game.Run(default, seat =>
        {
            if (seat.Position != 2 || game.Round > 2)
            {
                return;
            }

            var player = seat.Player;
            player.Hand.Clear();
            if (game.Round == 1)
            {
                AddReady(player, sarah, 0);
                player.Hand.AddRange([1, 2, 3]);
                Assert.True(player.Cast(1));
                Assert.Equal(0, player.TokenCount(GoldfishTokenType.Clue));
                Assert.True(player.Cast(2));
                Assert.Equal(1, player.TokenCount(GoldfishTokenType.Clue));
                Assert.True(player.Cast(3));
                Assert.Equal(1, player.TokenCount(GoldfishTokenType.Clue));
            }
            else
            {
                player.Hand.Add(4);
                Assert.True(player.Cast(4));
                Assert.Equal(2, player.TokenCount(GoldfishTokenType.Clue));
            }
        });

        Assert.Equal(GoldfishCardStatus.Full, sarah.ReadingStatus);
    }

    private static GoldfishCard FourthDoctor => Read("The Fourth Doctor", "Legendary Creature — Time Lord Doctor",
        "You may look at the top card of your library any time.\n" +
        "Would You Like A...? — Once each turn, you may play a historic land or cast a historic spell from the top of your library. When you do, create a Food token.");

    /// <summary>Uses the Fourth Doctor's historic land permission and creates a Food.</summary>
    [Fact]
    public void PlayLand_FourthDoctorHistoricLand_UsesPermissionAndCreatesFood()
    {
        GoldfishCard doctor = FourthDoctor;
        GoldfishCard land = Read("Test relic land", "Artifact Land", "{T}: Add {U}.");
        GoldfishCard next = Read("Next artifact", "Artifact", "{T}: Add {G}.");
        GoldfishPlayer player = Player([doctor], [land, next]);
        player.Resolve(0);

        Assert.True(player.Policy.PlayLand());

        Assert.Contains(player.Board, permanent => permanent.Card == land);
        Assert.Equal(1, player.TokenCount(GoldfishTokenType.Food));
        Assert.Equal(GoldfishCastResult.None, player.Policy.CastNext());
        Assert.Equal(next, player.Card(player.TopCard));
        Assert.Equal(GoldfishCardStatus.Full, doctor.ReadingStatus);
    }

    /// <summary>Pays the historic top spell's actual mana cost and triggers one Food creation.</summary>
    [Fact]
    public void CastNext_FourthDoctorHistoricSpell_RequiresManaAndCreatesFoodOnce()
    {
        GoldfishCard doctor = FourthDoctor;
        GoldfishCard first = Read("First artifact", "Artifact Creature", "", "{1}");
        GoldfishCard second = Read("Second artifact", "Artifact Creature", "", "{1}");
        GoldfishPlayer player = Player([doctor], [first, second]);
        player.Resolve(0);

        Assert.Equal(GoldfishCastResult.None, player.Policy.CastNext());
        Assert.Equal(0, player.TokenCount(GoldfishTokenType.Food));
        player.Mana.Float(new Mana(ManaColor.Blue, 2));

        Assert.Equal(GoldfishCastResult.Progress, player.Policy.CastNext());
        Assert.Contains(player.Board, permanent => permanent.Card == first);
        Assert.Equal(1, player.TokenCount(GoldfishTokenType.Food));
        Assert.Equal(GoldfishCastResult.None, player.Policy.CastNext());
        Assert.Equal(second, player.Card(player.TopCard));
    }

    /// <summary>Leaves a nonhistoric spell on top without consuming the Fourth Doctor's permission.</summary>
    [Fact]
    public void CastNext_FourthDoctorNonhistoricSpell_KeepsItOnTop()
    {
        GoldfishCard doctor = FourthDoctor;
        GoldfishCard spell = Read("Ordinary spell", "Sorcery", "You draw a card.", "{1}");
        GoldfishPlayer player = Player([doctor], [spell]);
        player.Resolve(0);
        player.Mana.Float(new Mana(ManaColor.Blue, 2));

        Assert.Equal(GoldfishCastResult.None, player.Policy.CastNext());
        Assert.Equal(spell, player.Card(player.TopCard));
        Assert.Equal(0, player.TokenCount(GoldfishTokenType.Food));
    }

    /// <summary>Creates a ship with the first-charge exile fixture enabled.</summary>
    private static GoldfishCard FirstChargeExileShip() => Read(
        "U.S.S. Enterprise-D, Galaxy-Class", "Legendary Artifact — Spacecraft",
        "Whenever one or more charge counters are put on U.S.S. Enterprise-D for the first time each turn, exile the top card of your library. You may play that card this turn.\nStation");

    /// <summary>Places a creature ready to attack in the scripted game.</summary>
    private static GoldfishPlayer.Permanent AddReady(GoldfishPlayer player, GoldfishCard card, int id = -1)
    {
        var permanent = new GoldfishPlayer.Permanent(card, id, -1, false, false, card.Power);
        player.Board.Add(permanent);
        return permanent;
    }

    /// <summary>Profiles a test card from its name, type, and Oracle wording.</summary>
    private static GoldfishCard Read(string name, string type, string text, string cost = "{0}", string power = "1") =>
        Assert.Single(GoldfishCardProfilerTests.Profile(
            GoldfishCardProfilerTests.Card(name, type, text, cost, System.Text.RegularExpressions.Regex.Matches(cost, @"\{([^}]+)\}")
                .Sum(symbol => int.TryParse(symbol.Groups[1].Value, out int amount) ? amount : symbol.Groups[1].Value == "X" ? 0 : 1))
            with
            {
                Power = power,
            }).Library, card => card.Name == name);

    /// <summary>Starts a player with the supplied rules fixture and deck settings.</summary>
    private static GoldfishPlayer Player(GoldfishCard[] commanders, GoldfishCard[] top, PodProfile? profile = null, bool open = true)
    {
        var script = new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true, RivalRoll = _ => 0, CombatRoll = () => 0 };
        var player = new GoldfishGame(Deck(commanders, Enumerable.Repeat(Blank, 7).Concat(top).ToArray()),
            profile, 1, 0, new GoldfishStatistics(), script).Player!;
        if (open)
        {
            player.Open();
            player.Hand.Clear();
        }

        return player;
    }

    /// <summary>Places the requested permanent in the fixture battlefield.</summary>
    private static void Add(GoldfishPlayer player, GoldfishCard card) =>
        player.Board.Add(new GoldfishPlayer.Permanent(card, -1, 0, false, false, card.Power));
}
