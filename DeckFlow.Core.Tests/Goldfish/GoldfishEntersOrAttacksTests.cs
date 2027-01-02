using DeckFlow.Core.Goldfish;
using Xunit;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises native entry and attack triggers, their searches, and free casts.</summary>
public sealed class GoldfishEntersOrAttacksTests
{
    private const string SpockText = "Strange new worlds — Whenever Commander Spock enters or attacks, reveal the top card of your library. "
        + "You may cast that card without paying its mana cost if that spell's mana value is equal to or less than the number of differently named lands you control. "
        + "If it's a land card, you may put it onto the battlefield tapped. If that card is still on top of your library, draw a card.";

    private const string KirkText = "Vigilance\nSpacecraft creatures you control get +3/+3.\n"
        + "Whenever Captain Kirk enters or attacks, search your library and/or graveyard for a basic land card or a card named Starship Enterprise, "
        + "reveal it, and put it into your hand. If you search your library this way, shuffle.";

    /// <summary>Recognizes the supported entry and attack abilities by their Oracle wording.</summary>
    [Fact]
    public void OracleProfilesUseAbilityText()
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var reveal = Assert.Single(spock.Effects);
        Assert.Equal(EffectKind.RevealTop, reveal.Kind);
        Assert.Equal(Trigger.EntersOrAttacks, reveal.Trigger);

        var kirk = ProfileCreature("Captain Kirk, Boldly Going", KirkText);
        var tutor = Assert.IsType<Tutor>(kirk.Search);
        Assert.True(tutor.BasicLand);
        Assert.Equal("Starship Enterprise", tutor.CardName);
        Assert.Equal(Trigger.EntersOrAttacks, tutor.Trigger);
        Assert.True(kirk.HasVigilance);
        var pump = Assert.Single(kirk.Effects);
        Assert.Equal(3, pump.Amount);
        Assert.True(pump.SpacecraftOnly);
    }

    /// <summary>Places the revealed land tapped and fires its landfall event.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RevealedLandEntersTappedAndFiresLandfall(bool attack)
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var player = Player(spock, [Land]);
        var observer = Add(player, Blank with
        {
            Effects = [new Effect(EffectKind.Charge, Trigger.Landfall, 4)],
        });

        TriggerSpock(player, spock, attack);

        var land = Assert.Single(player.Board, permanent => permanent.Land);
        Assert.True(land.Tapped);
        Assert.Equal(4, observer.Charge);
        Assert.Empty(player.Hand);
    }

    /// <summary>Reveals again when Spock attacks after the initial entry trigger.</summary>
    [Fact]
    public void SpockRevealsOnEntryAndAgainOnAttack()
    {
        var spock = ProfileCreature("Commander Spock", SpockText) with { HasHaste = true };
        var player = Player(spock, [Land, Land]);

        Assert.True(player.Cast(0));
        Assert.Single(player.Board, permanent => permanent.Land);
        GoldfishCombat.Attack(player);

        Assert.Equal(2, player.Board.Count(permanent => permanent.Land && permanent.Tapped));
        Assert.Empty(player.Hand);
    }

    /// <summary>Uses distinct land names for the free-cast threshold and keeps the new creature out of the attack.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void FreeCastUsesLandNamesAndDoesNotAddAttacker(bool attack, bool distinct)
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var recruit = Spell("Recruit", 3) with { IsPermanent = true, IsCreature = true, HasHaste = true, Power = 10 };
        var player = Player(spock, [recruit]);
        AddLands(player, distinct ? ["Plains", "Island", "Mountain"] : ["Plains", "Plains", "Plains"]);

        TriggerSpock(player, spock, attack);

        Assert.Equal(distinct, player.Board.Any(permanent => permanent.Card.Name == recruit.Name));
        Assert.Equal(!distinct, player.Hand.Contains(8));
        Assert.Equal(attack ? (double)spock.Power : 0, ((GoldfishGame)player.Driver).Rivals.Sum(rival => 40 - rival.Life));
    }

    private static GoldfishCard Janice => ProfileCreature("Janice Rand, Essential Aide",
        "Whenever a commander you control enters or attacks, put a +1/+1 counter on it, then reveal cards from the top of your library until you reveal a land card. Put that card onto the battlefield tapped and the rest on the bottom of your library in a random order.");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SoloEntry_RevealedListenerMissesEntryButSeesNextAttack(bool cast)
    {
        var player = SoloPlayer([Janice, Land, Land]);
        if (cast)
        {
            Assert.True(player.Cast(0, free: true));
        }
        else
        {
            player.Resolve(0);
        }

        var commander = Assert.Single(player.Board, p => p.Id == 0);
        Assert.Contains(player.Board, p => p.Id == 9);
        Assert.Equal(0, commander.PowerCounters);
        player.FireAttackTriggers(commander);
        Assert.Equal(1, commander.PowerCounters);
        Assert.Null(((GoldfishGame)player.Driver).StackStopReason);
    }

    [Fact]
    public void SoloAttack_RevealedListenerMissesAllSimultaneousAttackers()
    {
        var player = SoloPlayer([Janice, Land, Land]);
        var first = new GoldfishPlayer.Permanent(player.Card(0), 0, -1, false, false, 2);
        var second = new GoldfishPlayer.Permanent(player.Card(1), 1, -1, false, false, 2);
        player.Board.Add(first);
        player.Board.Add(second);

        player.Driver.Attack([first, second]);

        Assert.Contains(player.Board, p => p.Id == 9);
        Assert.Equal(0, first.PowerCounters);
        Assert.Equal(0, second.PowerCounters);
        Assert.Null(((GoldfishGame)player.Driver).StackStopReason);
    }

    [Fact]
    public void SoloEntry_PreexistingListenerSeesEntryAndAttack()
    {
        var player = SoloPlayer([Land, Land, Land, Land], Janice);
        player.Resolve(2);
        Assert.True(player.Cast(0, free: true));
        var commander = Assert.Single(player.Board, p => p.Id == 0);
        Assert.Equal(1, commander.PowerCounters);

        player.FireAttackTriggers(commander);

        Assert.Equal(2, commander.PowerCounters);
        Assert.Null(((GoldfishGame)player.Driver).StackStopReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SoloReveal_SpellAndItsDrawResolveBeforeExistingCommanderListener(bool attack)
    {
        var crew = ProfileCreature("Crew", "When this creature enters, draw a card.");
        var player = SoloPlayer([crew, Land, Land], Janice);
        player.Resolve(2);

        if (attack)
        {
            var commander = new GoldfishPlayer.Permanent(player.Card(0), 0, -1, false, false, 2);
            player.Board.Add(commander);
            player.FireAttackTriggers(commander);
        }
        else
        {
            Assert.True(player.Cast(0, free: true));
        }

        Assert.Contains(player.Board, p => p.Id == 9);
        Assert.Equal(10, Assert.Single(player.Hand));
        Assert.Contains(player.Board, p => p.Id == 11 && p.Land && p.Tapped);
        Assert.Equal(1, Assert.Single(player.Board, p => p.Id == 0).PowerCounters);
        Assert.Null(((GoldfishGame)player.Driver).StackStopReason);
    }

    [Fact]
    public void SoloAttack_SearchesAtResolutionOnBothEvents()
    {
        var kirk = ProfileCreature("Captain Kirk, Boldly Going", KirkText);
        var player = SoloPlayer([Land, Spell("Starship Enterprise", 6), Land], commander: kirk);
        Assert.True(player.Cast(0, free: true));
        Assert.Equal(9, Assert.Single(player.Hand));
        var captain = Assert.Single(player.Board, p => p.Id == 0);

        player.FireAttackTriggers(captain);

        Assert.Equal(new[] { 9, 10 }, player.Hand);
        Assert.Null(((GoldfishGame)player.Driver).StackStopReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TableAttack_ExistingListenerResolvesBeforeRevealOrAfterNestedSpell(bool revealFirst)
    {
        var crew = ProfileCreature("Crew", "When this creature enters, draw a card.");
        var spock = ProfileCreature("Commander Spock", SpockText);
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            TriggerRank = frame => revealFirst ? -frame.Id : frame.Id,
        };
        TableAttack(spock, [crew, Land, Land], pilot, (player, commander) =>
        {
            player.Board.Add(new GoldfishPlayer.Permanent(player.Card(2), 2, -1, false, true, 2));
            player.Driver.Attack([commander]);

            Assert.Equal(1, commander.PowerCounters);
            if (revealFirst)
            {
                Assert.Contains(player.Board, p => p.Id == 9);
                Assert.Equal(10, Assert.Single(player.Hand));
            }
            else
            {
                // The first reveal puts the crew on the bottom before the commander reveals a land.
                Assert.DoesNotContain(player.Board, p => p.Id == 9);
                Assert.Empty(player.Hand);
                Assert.Contains(player.Board, p => p.Id == 10 && p.Tapped);
            }
            Assert.Contains(player.Board, p => p.Id == 11 && p.Tapped);
        }, Janice);
    }

    [Fact]
    public void TableAttack_RevealedListenerMissesBothAttackDeclarations()
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var pilot = new GoldfishStackPilot { UseCardModels = true, RecordTrace = true };
        TableAttack(spock, [Janice, Land, Land], pilot, (player, commander) =>
        {
            var partner = new GoldfishPlayer.Permanent(player.Card(1), 1, -1, false, false, 2);
            player.Board.Add(partner);
            player.Driver.Attack([commander, partner]);

            Assert.True(commander.Tapped);
            Assert.True(partner.Tapped);
            Assert.Contains(player.Board, p => p.Id == 9);
            Assert.Equal(0, commander.PowerCounters);
            Assert.Equal(0, partner.PowerCounters);
            Assert.Single(pilot.Trace, line => line.StartsWith("Trigger ") && line.Contains("source=0 "));
        });
    }

    [Fact]
    public void TableAttack_SearchWaitsForPriorityAndSurvivesSourceRemoval()
    {
        var kirk = ProfileCreature("Captain Kirk, Boldly Going", KirkText);
        GoldfishPlayer? owner = null;
        bool responded = false;
        GoldfishStackPilot pilot = null!;
        pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (responded || owner is null || pilot.CurrentStep != GoldfishStackPilot.TurnStep.DeclareAttackers || pilot.Depth == 0)
                {
                    return;
                }
                responded = true;
                Assert.Empty(owner.Hand);
                owner.RemoveFromBoard(Assert.Single(owner.Board, p => p.Id == 0));
            },
        };
        TableAttack(kirk, [Land, Land], pilot, (player, captain) =>
        {
            owner = player;
            player.Driver.Attack([captain]);
            Assert.True(responded);
            Assert.True(captain.Removed);
            Assert.Equal(9, Assert.Single(player.Hand));
        });
    }

    private static void TableAttack(GoldfishCard commander, GoldfishCard[] top, GoldfishStackPilot pilot,
        Action<GoldfishPlayer, GoldfishPlayer.Permanent> check, GoldfishCard? opening = null)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([commander, ProfileCreature("Partner", "Haste")], [opening ?? Blank, .. Enumerable.Repeat(Blank, 6), .. top]);
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = active.Player;
            player.Hand.Clear();
            AddLands(player, ["Plains", "Island", "Mountain"]);
            var source = new GoldfishPlayer.Permanent(player.Card(0), 0, -1, false, false, commander.Power);
            player.Board.Add(source);
            check(player, source);
            ran = true;
        });
        Assert.True(ran);
        Assert.Null(pilot.StopReason);
    }

    private static GoldfishPlayer SoloPlayer(GoldfishCard[] top, GoldfishCard? opening = null, GoldfishCard? commander = null)
    {
        var first = commander ?? ProfileCreature("Commander Spock", SpockText);
        var second = ProfileCreature("Partner", "Haste");
        var deck = Deck([first, second], [opening ?? Blank, .. Enumerable.Repeat(Blank, 6), .. top]);
        var game = new GoldfishGame(deck, null, 1, 0, null,
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true, CombatRoll = () => .99 }, useStack: true);
        var player = game.Player!;
        player.Open();
        player.Hand.Clear();
        player.BeginTriggerTurn();
        AddLands(player, ["Plains", "Island", "Mountain"]);
        return player;
    }

    /// <summary>Fires the cast triggers even when the rival counters the free spell.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RivalCountersFreeSpellButCastTriggersStillFire(bool attack)
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var recruit = Spell("Recruit", 3) with { IsPermanent = true, IsCreature = true, Power = 10 };
        var player = Player(spock, [recruit], counter: true);
        AddLands(player, ["Plains", "Island", "Mountain"]);
        var observer = Add(player, Blank with
        {
            Effects = [new Effect(EffectKind.Charge, Trigger.SpellCast, 1)],
        });

        TriggerSpock(player, spock, attack);

        Assert.Equal(1, observer.Charge);
        Assert.Equal(1, ((GoldfishGame)player.Driver).Statistics!.Counters);
        Assert.DoesNotContain(player.Board, permanent => permanent.Card.Name == recruit.Name);
        Assert.Empty(player.Hand);
    }

    /// <summary>Draws a revealed answer instead of casting it on either trigger.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HeldAnswerIsDrawnAtEitherEvent(bool attack)
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var answer = Spell("Counterspell", 2) with { Answers = Answer.Counterspell };
        var player = Player(spock, [answer]);
        AddLands(player, ["Plains", "Island", "Mountain"]);

        TriggerSpock(player, spock, attack);

        Assert.Equal(8, Assert.Single(player.Hand));
    }

    /// <summary>Leaves Spock's entry trigger inactive when his spell is countered.</summary>
    [Fact]
    public void CounteredSpockRevealsNothing()
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var player = Player(spock, [Land], counter: true);

        Assert.False(player.Cast(0));

        Assert.Empty(player.Board);
        Assert.Empty(player.Hand);
        Assert.Equal(8, player.Library[^1]);
    }

    /// <summary>Uses zero for an X cost when the spell is cast free.</summary>
    [Fact]
    public void FreeXSpellUsesZero()
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var spell = Assert.Single(Profile(Card("X draw", "Sorcery", "Draw X cards.", "{X}")).Library,
            card => card.Name == "X draw");
        var player = Player(spock, [spell, Land]);

        player.Resolve(0);

        Assert.Empty(player.Hand);
        Assert.Equal(9, player.Library[^1]);
    }

    /// <summary>Applies devotion-based life loss to the spell cast through the free ability.</summary>
    [Fact]
    public void FreeCastAppliesDevotionBasedLifeLoss()
    {
        var spock = ProfileCreature("Commander Spock", SpockText);
        var merchant = Assert.Single(Profile(Card("Gray Merchant of Asphodel", "Creature — Zombie",
            "When this creature enters, each opponent loses X life, where X is your devotion to black.",
            "{3}{B}{B}", 5) with
        { Power = "2" }).Library, card => card.Name == "Gray Merchant of Asphodel");
        var player = Player(spock, [merchant, Land]);
        AddLands(player, ["Plains", "Island", "Swamp", "Mountain", "Forest"]);

        player.Resolve(0);

        Assert.Single(player.Board, permanent => permanent.Card.Name == merchant.Name);
        Assert.All(((GoldfishGame)player.Driver).Rivals, rival => Assert.Equal(38d, rival.Life));
    }

    /// <summary>Lets Kirk find a basic or the specifically named land.</summary>
    [Theory]
    [InlineData(3, false, false, 8)]
    [InlineData(5, false, false, 10)]
    [InlineData(5, true, false, 8)]
    [InlineData(5, false, true, 8)]
    public void KirkChoosesBasicOrExactName(int lands, bool inHand, bool inPlay, int expected)
    {
        var kirk = ProfileCreature("Captain Kirk, Boldly Going", KirkText);
        var enterprise = Spell("STARSHIP ENTERPRISE", 6);
        var player = Player(kirk, [Land, Spell("Starship Enterprise-A", 6), enterprise, enterprise]);
        AddLands(player, Enumerable.Repeat("Plains", lands));
        if (inHand)
        {
            player.Hand.Add(11);
        }

        if (inPlay)
        {
            Add(player, enterprise);
        }

        player.Resolve(0);

        Assert.Equal(expected, player.Hand[^1]);
    }

    /// <summary>Limits Kirk's attack search to his controller's attack.</summary>
    [Fact]
    public void KirkSearchesOnOwnAttackOnly()
    {
        var kirk = ProfileCreature("Captain Kirk, Boldly Going", KirkText) with { HasHaste = true };
        var player = Player(kirk, [Land, Spell("Starship Enterprise", 6), Land]);
        AddLands(player, ["Plains", "Plains", "Plains"]);
        player.Resolve(0);
        Assert.Equal(8, Assert.Single(player.Hand));

        var captain = Assert.Single(player.Board, permanent => !permanent.Land);
        captain.Tapped = true;
        Add(player, kirk with { Name = "Crew", Search = null }, entered: -1);
        GoldfishCombat.Attack(player);
        Assert.Equal(8, Assert.Single(player.Hand));

        captain.Tapped = false;
        GoldfishCombat.Attack(player);
        Assert.Equal(new[] { 8, 9 }, player.Hand);
    }

    /// <summary>Fires other supported entry-or-attack abilities at both events.</summary>
    [Fact]
    public void OtherEntersOrAttacksEffectsFireTwice()
    {
        var observer = ProfileCreature("Observer", "Whenever Observer enters or attacks, draw a card.");
        var player = Player(observer, [Land, Land]);

        player.Resolve(0);
        Add(player, observer, entered: -1);
        GoldfishCombat.Attack(player);

        Assert.Equal(new[] { 8, 9 }, player.Hand);
    }

    /// <summary>Preserves the established solo report for a deck without this feature.</summary>
    [Fact]
    public void FeatureFreeDeckKeepsItsEstablishedSoloReport()
    {
        var commander = Spell("Commander", 0) with { IsCreature = true, IsPermanent = true, Power = 21 };
        var neutral = Assert.Single(Profile(Card("Neutral fixture", "Enchantment", "Scry 1.")).Library,
            card => card.Name == "Neutral fixture");
        GoldfishDeck deck = Deck([commander], [neutral]);
        var expected = new GoldfishStatistics();
        for (int game = 0; game < 100; game++)
        {
            expected.Add(GoldfishStatistics.Outcome.CommanderDamage, 4);
        }

        var baseline = new GoldfishReport(new PodResult(null, expected, null), [], deck.UnmodelledCardNames, deck.Coverage);
        var result = GoldfishSimulator.Run(deck, new GoldfishOptions { Games = 100, Seed = 17, Brackets = [] });

        Assert.Equal(Snapshot(baseline), Snapshot(result));
        Assert.Equal(GoldfishReportText.Format(baseline, []), GoldfishReportText.Format(result, []));
    }

    /// <summary>Profiles a creature with the supplied entry or attack wording.</summary>
    private static GoldfishCard ProfileCreature(string name, string text) =>
        Assert.Single(Profile(Card(name, "Legendary Creature — Human Officer", text, "{2}{U}", 3)
            with
        { Power = "2" }).Library, card => card.Name == name);

    /// <summary>Starts a player with the fixture creatures and game state.</summary>
    private static GoldfishPlayer Player(GoldfishCard commander, GoldfishCard[] top, bool counter = false)
    {
        var script = new GoldfishScript
        {
            KeepDeckOrder = true,
            KeepOpeningHand = true,
            RivalAnswers = [[GoldfishRival.Answer.Counterspell], [], []],
            RivalRoll = _ => 0,
            CombatRoll = () => .99,
        };
        var deck = Deck([commander], Enumerable.Repeat(Blank, 7).Concat(top).ToArray());
        var player = new GoldfishGame(deck, counter ? PodProfile.ForBracket(3) : null,
            1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        player.Hand.Clear();
        return player;
    }

    /// <summary>Fires the requested event for the Spock fixture.</summary>
    private static void TriggerSpock(GoldfishPlayer player, GoldfishCard spock, bool attack)
    {
        if (attack)
        {
            Add(player, spock, entered: -1);
            GoldfishCombat.Attack(player);
        }
        else
        {
            player.Resolve(0);
        }
    }

    /// <summary>Adds lands to the controller's battlefield for the land-name calculation.</summary>
    private static void AddLands(GoldfishPlayer player, IEnumerable<string> names)
    {
        foreach (string name in names)
        {
            player.Board.Add(new GoldfishPlayer.Permanent(Land with { Name = name }, -1, 0, true, false, 0));
        }
    }

    /// <summary>Places a card on the fixture battlefield.</summary>
    private static GoldfishPlayer.Permanent Add(GoldfishPlayer player, GoldfishCard card, int entered = 0)
    {
        var permanent = new GoldfishPlayer.Permanent(card, -1, entered, false, false, card.Power);
        player.Board.Add(permanent);
        return permanent;
    }
}
