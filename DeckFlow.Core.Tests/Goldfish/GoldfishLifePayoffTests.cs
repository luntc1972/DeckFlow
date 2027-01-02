using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishLifePayoffTests
{
    private const string Spirit = "Enduring Tenacity";
    private const string Drain = "Whenever you gain life, target opponent loses that much life.";
    private const string Return = "When Enduring Tenacity dies, if it was a creature, return it to the battlefield under its owner's control. It's an enchantment.";
    internal const string Tenacity = Drain + "\n" + Return + " (It's not a creature.)";
    private const string Healer = "Haliya, Guided by Light";
    private const string Entry = "Whenever Haliya or another creature or artifact you control enters, you gain 1 life.";
    private const string Draw = "At the beginning of your end step, draw a card if you've gained 3 or more life this turn.";
    private const string Guild = "Lotho, Corrupt Shirriff";
    private const string Treasure = "Whenever a player casts their second spell each turn, you lose 1 life and create a Treasure token.";
    private const string Reminder = " (It's an artifact with \"{T}, Sacrifice this token: Add one mana of any color.\")";
    private const string Orb = "Zuran Orb";
    private const string Sacrifice = "Sacrifice a land: You gain 2 life.";

    [Theory]
    [InlineData(Spirit, "Enchantment Creature", Tenacity, 2)]
    [InlineData(Healer, "Legendary Creature", Entry + "\n" + Draw, 2)]
    [InlineData(Guild, "Legendary Creature", Treasure + Reminder, 1)]
    [InlineData(Guild, "Legendary Creature", Treasure, 1)]
    [InlineData(Orb, "Artifact", Sacrifice, 1)]
    public void Profile_DisabledOrStale_SkipsTheDeclaredAbilities(string name, string type, string text, int count)
    {
        var disabled = LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        Assert.Empty(Read(name, type, text, disabled).Effects);
        Assert.Empty(Read(name, type, text + " Draw another card.").Effects);
        Assert.Empty(Read(name, "Instant", text).Effects);
        var card = Read(name, type, text);
        Assert.Equal(count, card.Effects.Count);
        Assert.Equal(GoldfishCardStatus.Full, card.ReadingStatus);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Death_ReturnsOnlyTheSameObjectOnce_StillDrainsTheActualGain(bool stack, bool moved)
    {
        const string name = "Iria, Echo Keeper";
        string line = Return.Replace(Spirit, "Iria");
        var rules = Rules(name,
            new { line = Drain, requires = "enchantmentCreature", when = "lifeGained", kind = "targetLosesLifeGained" },
            new { line, requires = "enchantmentCreature", when = "diesAsCreature", kind = "returnAsEnchantment" });
        var card = Read(name, "Enchantment Creature", Drain + "\n" + line, rules);
        bool responded = false;
        Run([card], rules, stack, (game, pilot) =>
        {
            var owner = game.Seats[0].Player;
            var creature = Deploy(owner, 1);
            Act(pilot, () => owner.Remove(creature));
            Assert.Equal(stack, responded);
            if (moved)
            {
                Assert.Empty(owner.Board);
                Assert.Contains(1, owner.Graveyard);
                return;
            }

            var enchantment = Assert.Single(owner.Board);
            Assert.NotSame(creature, enchantment);
            Assert.False(enchantment.Creature);
            Assert.Equal(CardType.Enchantment, enchantment.Card.Types);
            Assert.DoesNotContain(1, owner.Graveyard);
            Act(pilot, () => owner.GainLife(5));
            Assert.Equal(45, game.Seats[0].Life);
            Assert.Equal(5, game.Seats.Skip(1).Sum(seat => 40 - seat.Life));
            Act(pilot, () => owner.Remove(enchantment));
            Assert.Empty(owner.Board);
            Assert.Contains(1, owner.Graveyard);
        }, (game, pilot) =>
        {
            if (responded || pilot.Depth != 1)
            {
                return;
            }
            responded = true;
            var owner = game.Seats[0].Player;
            Assert.Empty(owner.Board);
            Assert.Contains(1, owner.Graveyard);
            if (moved)
            {
                Assert.True(owner.TakeFromGraveyard(1));
                owner.RecordGraveyardCard(1);
            }
        });
    }

    [Fact]
    public void GainLife_PilotRetainsTargetAfterAnotherOpponentBecomesLegal()
    {
        var spirit = Read(Spirit, "Enchantment Creature", Tenacity);
        bool responded = false;
        Run([spirit], GoldfishCardRules.Default, true, (game, pilot) =>
        {
            var owner = game.Seats[0].Player;
            Deploy(owner, 1);
            game.Seats[2].ProtectedUntilUntap = true;
            game.Seats[3].ProtectedUntilUntap = true;
            Act(pilot, () => owner.GainLife(4));
            Assert.True(responded);
            Assert.All(game.Seats.Skip(1), seat => Assert.Equal(40, seat.Life));
        }, (game, pilot) =>
        {
            if (responded || pilot.Depth != 1)
            {
                return;
            }
            responded = true;
            game.Seats[1].ProtectedUntilUntap = true;
            game.Seats[2].ProtectedUntilUntap = false;
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Entry_CountsSelfArtifactCreaturesAndResourcesOnce_DrawChecksTotalNotNet(bool stack, bool enough)
    {
        const string name = "Lira, Guild Medic";
        string entry = Entry.Replace("Haliya", "Lira").Replace("1 life", "2 life");
        string draw = Draw.Replace("3 or", "6 or");
        var rules = Rules(name,
            new { line = entry, requires = "creature", when = "creatureOrArtifactEnters", kind = "gainLife", count = 2 },
            new { line = draw, requires = "creature", when = "endStep", kind = "draw", count = 1, minimumLifeGained = 6 });
        var healer = Read(name, "Creature", entry + "\n" + draw, rules);
        var construct = Read("Fixture", "Artifact Creature", "");
        Run([healer, construct], rules, stack, (game, pilot) =>
        {
            var player = game.Seats[0].Player;
            foreach (int id in new[] { 1, 2 })
            {
                Assert.True(player.Hand.Remove(id));
                Act(pilot, () => player.Resolve(id));
            }
            Assert.Equal(4, player.LifeGainedThisTurn);
            if (enough)
            {
                Act(pilot, () => player.MakeTokens(GoldfishTokenType.Treasure, 1));
            }
            Assert.Equal(enough ? 6 : 4, player.LifeGainedThisTurn);
            int hand = player.Hand.Count;
            Act(pilot, () =>
            {
                player.Driver.ChangeLife(-10, checkForLoss: true);
                player.QueueTrigger(Trigger.EndStep);
                player.ResolveTriggers();
            });
            Assert.Equal(hand + (enough ? 1 : 0), player.Hand.Count);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_SecondSpell_TriggersForEachCasterAndOnlyTheSecondSpell(bool stack)
    {
        const string name = "Market Clerk";
        string line = Treasure.Replace("1 life", "2 life");
        var rules = Rules(name,
            new { line, requires = "creature", when = "playerSecondSpell", kind = "loseLifeAndCreateTreasure", count = 1, lifeLoss = 2 });
        var collector = Read(name, "Creature", line + Reminder, rules);
        Run([collector], rules, stack, (game, pilot) =>
        {
            var owner = game.Seats[0];
            Deploy(owner.Player, 1);
            for (int seat = 0; seat < 3; seat++)
            {
                var caster = game.Seats[seat].Player;
                for (int cast = 1; cast <= 3; cast++)
                {
                    Act(pilot, () => caster.TakeFromOrigin(caster.Hand[0]));
                    int triggers = seat + (cast >= 2 ? 1 : 0);
                    Assert.Equal(40 - triggers * 2, owner.Life);
                    Assert.Equal(triggers, owner.Player.Mana.Treasure);
                }
            }
        });
    }

    [Theory]
    [InlineData(false, 9)]
    [InlineData(true, 9)]
    [InlineData(false, 10)]
    [InlineData(true, 10)]
    public void Activate_SacrificesOneTappedLandBeforePriority_ResolvesWithoutSource(bool stack, int life)
    {
        const string name = "Wishing Stone";
        string line = Sacrifice.Replace("2 life", "4 life");
        var rules = Rules(name,
            new { line, requires = "artifact", when = "activation", kind = "gainLife", count = 4, sacrifice = "land", lifeAtMost = 9 });
        var stone = Read(name, "Artifact", line, rules);
        bool responded = false;
        Run([stone, Land, Land, Land], rules, stack, (game, _) =>
        {
            var owner = game.Seats[0];
            owner.Life = life;
            var player = owner.Player;
            Deploy(player, 1);
            var untapped = Deploy(player, 2);
            player.Tap(Deploy(player, 3));
            player.Tap(Deploy(player, 4));
            player.Policy.Activate();
            player.Policy.Activate();
            bool activated = life == 9;
            Assert.Equal(stack && activated, responded);
            Assert.Equal(life + (activated ? 4 : 0), owner.Life);
            Assert.Contains(untapped, player.Board);
            Assert.False(untapped.Tapped);
            Assert.Equal(activated ? 2 : 3, player.Board.Count(piece => piece.Land));
        }, (game, pilot) =>
        {
            if (responded || pilot.Depth != 1)
            {
                return;
            }
            responded = true;
            var owner = game.Seats[0];
            Assert.Equal(9, owner.Life);
            Assert.Contains(3, owner.Player.Graveyard);
            owner.Player.Remove(owner.Player.Board.Single(piece => piece.Id == 1));
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Activate_HighLife_OnlyOneLandWhenItCanFundADraw(bool stack, bool enabled)
    {
        const string name = "Niv-Mizzet, Ghost Counsel";
        const string text = "Whenever you gain life, you may pay that much life. If you do, draw that many cards.\n"
            + "{T}: Each opponent loses 1 life and you gain 1 life.";
        var rules = enabled ? GoldfishCardRules.Default : LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        var source = Read(Orb, "Artifact", Sacrifice, rules);
        var gain = Read(name, "Creature", text, rules);
        Run([source, gain, Land, Land], rules, stack, (game, _) =>
        {
            var owner = game.Seats[0];
            var player = owner.Player;
            Deploy(player, 1);
            player.Tap(Deploy(player, 2));
            player.Tap(Deploy(player, 3));
            player.Tap(Deploy(player, 4));
            int hand = player.Hand.Count;
            player.Policy.Activate();
            player.Policy.Activate();
            Assert.Equal(40, owner.Life);
            Assert.Equal(hand + (enabled ? 2 : 0), player.Hand.Count);
            Assert.Equal(enabled ? 1 : 2, player.Board.Count(piece => piece.Land));
        });
    }

    [Theory]
    [InlineData(Spirit, "Enchantment Creature", Tenacity, "that much life", "as an enchantment")]
    [InlineData(Guild, "Legendary Creature", Treasure, "lose 1 life", "second spell")]
    [InlineData(Healer, "Legendary Creature", Entry + "\n" + Draw, "creature or artifact", "3 or more life")]
    [InlineData(Orb, "Artifact", Sacrifice, "sacrifice a land", "gain 2 life")]
    [InlineData("Patient Observer", "Creature", "At the beginning of your end step, draw two cards if you've gained 4 or more life this turn.",
        "draw 2 cards", "4 or more life")]
    public void Describe_PrintedConditionsAndCosts_PreservesAbilityMeaning(string name, string type, string text, string first, string second)
    {
        var card = Read(name, type, text);
        var reading = new GoldfishReading(name, text, GoldfishReadingOutcome.Effects, card.Effects);
        string description = GoldfishReadingDescription.Describe(reading);
        Assert.Contains(first, description);
        Assert.Contains(second, description);
    }

    [Fact]
    public void Cast_SecondSpellAtOneLife_SoloLosesBeforeTreasureCanGainLife()
    {
        var collector = Read(Guild, "Legendary Creature", Treasure);
        var healer = Read(Healer, "Legendary Creature", Entry + "\n" + Draw);
        var deck = Deck([Blank], [collector, healer, Blank, Blank]) with { CardRules = GoldfishCardRules.Default };
        var game = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true });
        var player = game.Player!;
        player.Open();
        Deploy(player, 1);
        Deploy(player, 2);
        game.Life = 1;
        player.TakeFromOrigin(player.Hand[0]);
        player.TakeFromOrigin(player.Hand[0]);
        Assert.Equal(GoldfishStatistics.Outcome.LifeTotal, game.Result);
        Assert.Equal(0, game.Life);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_SecondSpellAtOneLife_TableLosesBeforeTreasureCanGainLife(bool stack)
    {
        var collector = Read(Guild, "Legendary Creature", Treasure);
        var healer = Read(Healer, "Legendary Creature", Entry + "\n" + Draw);
        Run([collector, healer], GoldfishCardRules.Default, stack, (game, pilot) =>
        {
            var owner = game.Seats[0];
            var player = owner.Player;
            Deploy(player, 1);
            Deploy(player, 2);
            owner.Life = 1;
            Act(pilot, () => player.TakeFromOrigin(player.Hand[0]));
            Act(pilot, () => player.TakeFromOrigin(player.Hand[0]));
            Assert.NotNull(owner.Loss);
            Assert.Equal(0, owner.Life);
        });
    }

    [Fact]
    public void Load_MismatchedAmountsTypesOrCosts_RejectsDefinition()
    {
        Assert.Throws<InvalidDataException>(() => Rules("A",
            new { line = Draw, requires = "creature", when = "endStep", kind = "draw", count = 1, minimumLifeGained = 2 }));
        Assert.Throws<InvalidDataException>(() => Rules("B",
            new { line = Sacrifice, requires = "artifact", when = "activation", kind = "gainLife", count = 2, sacrifice = "creature", lifeAtMost = 8 }));
        Assert.Throws<InvalidDataException>(() => Rules("C",
            new { line = Treasure, requires = "creature", when = "playerSecondSpell", kind = "loseLifeAndCreateTreasure", count = 1, lifeLoss = 2 }));
        Assert.Throws<InvalidDataException>(() => Rules("D",
            new { line = Return, requires = "enchantmentCreature", when = "diesAsCreature", kind = "returnAsEnchantment" }));
    }

    private const string Artillery = "Lux Artillery";
    private const string CounterCheck = "At the beginning of your end step, if there are thirty or more counters among artifacts and creatures you control, this artifact deals 10 damage to each opponent.";

    [Fact]
    public void Profile_EndStepCounterThreshold_RequiresExactLineAndSupportedType()
    {
        var disabled = LocalRules(JsonSerializer.Serialize(new { card = Artillery, enabled = false }));
        Assert.Empty(Read(Artillery, "Artifact", CounterCheck, disabled).Effects);
        Assert.Empty(Read(Artillery, "Artifact", CounterCheck + " Draw a card.").Effects);
        Assert.Empty(Read(Artillery, "Artifact", CounterCheck + " (Extra rider.)").Effects);
        Assert.Empty(Read(Artillery, "Enchantment", CounterCheck).Effects);
        var card = Read(Artillery, "Artifact", "Whenever you cast an artifact creature spell, it gains sunburst.\n" + CounterCheck);
        Assert.Equal(Trigger.EndStep, Assert.Single(card.Effects).Trigger);
        Assert.True(card.Lines[0].NeedsReading);
        Assert.False(card.Lines[1].NeedsReading);
        Assert.Throws<InvalidDataException>(() => Rules("Fixture", new
        {
            line = CounterCheck,
            requires = "artifact",
            when = "endStep",
            kind = "damageEachOpponent",
            minimumArtifactCreatureCounters = 29,
            count = 10,
        }));
    }

    [Theory]
    [InlineData(false, 29, 30, 0)]
    [InlineData(true, 29, 30, 0)]
    [InlineData(false, 30, 29, 0)]
    [InlineData(true, 30, 29, 0)]
    [InlineData(false, 30, 30, 10)]
    [InlineData(true, 30, 30, 10)]
    public void QueueEndStep_ThresholdMustHoldAtAnnouncementAndResolution(bool stack, int before, int after, int damage)
    {
        Run([Read(Artillery, "Artifact", CounterCheck)], GoldfishCardRules.Default, stack, (game, pilot) =>
        {
            var player = game.Seats[0].Player;
            var source = Deploy(player, 1);
            Act(pilot, () =>
            {
                source.Charge = before;
                player.QueueTrigger(Trigger.EndStep);
                source.Charge = after;
                player.ResolveTriggers();
            });
            Assert.Equal(40, game.Seats[0].Life);
            Assert.All(game.Seats.Skip(1), rival => Assert.Equal(40 - damage, rival.Life));
        });
    }

    [Theory]
    [InlineData(false, 1, 0)]
    [InlineData(true, 1, 0)]
    [InlineData(false, 2, 4)]
    [InlineData(true, 2, 4)]
    public void QueueEndStep_AliasCountsEachArtifactCreatureOnce(bool stack, int charge, int damage)
    {
        string line = CounterCheck.Replace("thirty", "five").Replace("10 damage", "4 damage");
        var rules = Rules("Monitor", new
        {
            line,
            requires = "artifact",
            when = "endStep",
            kind = "damageEachOpponent",
            minimumArtifactCreatureCounters = 5,
            count = 4,
        });
        Run([Read("Monitor", "Artifact", line, rules), Read("Body", "Artifact Creature", ""),
            Read("Other", "Enchantment", "")], rules, stack, (game, pilot) =>
        {
            var player = game.Seats[0].Player;
            Deploy(player, 1).Charge = charge;
            Deploy(player, 2).PowerCounters = 3;
            Deploy(player, 3).Charge = 20;
            Act(pilot, () =>
            {
                player.QueueTrigger(Trigger.EndStep);
                player.ResolveTriggers();
            });
            Assert.Equal(40 - damage, game.Seats[1].Life);
        });
    }

    private const string Share = "Smuggler's Share";
    private const string Rewards = "At the beginning of each end step, draw a card for each opponent who drew two or more cards this turn, then create a Treasure token for each opponent who had two or more lands enter the battlefield under their control this turn.";

    [Fact]
    public void Profile_EndStepRewards_RequireTheExactPrintedEventAndPayoff()
    {
        var disabled = LocalRules(JsonSerializer.Serialize(new { card = Share, enabled = false }));
        Assert.Empty(Read(Share, "Enchantment", Rewards, disabled).Effects);
        Assert.Empty(Read(Share, "Enchantment", Rewards + " Draw two cards.").Effects);
        Assert.Empty(Read(Share, "Enchantment", Rewards + " (Extra rider.)").Effects);
        Assert.Empty(Read(Share, "Artifact", Rewards).Effects);
        Assert.Single(Read(Share, "Enchantment", Rewards).Effects);
        Assert.Empty(Read("Monitor", "Enchantment", Rewards).Effects);
        Assert.Throws<InvalidDataException>(() => Rules("Monitor", new
        {
            line = Rewards,
            requires = "enchantment",
            when = "eachEndStep",
            kind = "perOpponent",
            rewards = new[] { new { action = "draw", watch = "draw", minimum = 3 } },
        }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void PlayOwnTurn_EachEndStep_OnlyCountsQualifyingRivalsForThisTurn(bool stack, bool extra)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [Land, Land]);
        decks[1] = Deck([Blank], [Read(Share, "Enchantment", Rewards),
            Read("Own benefit", "Enchantment", "At the beginning of your end step, you gain 3 life.")]);
        decks[2] = Deck([Blank], [Land, Land]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, stackPilot: pilot);
        int turns = 0;
        game.Run(default, active =>
        {
            if (game.Turn > 2)
            {
                return;
            }

            var owner = game.Seats[1];
            if (game.Turn == 1)
            {
                Deploy(owner.Player, 1);
                Deploy(owner.Player, 2);
                Act(pilot, () =>
                {
                    owner.Player.Draw(2);
                    if (extra)
                    {
                        active.Player.Draw(2);
                    }
                    var another = game.Seats[2].Player;
                    another.Draw(extra ? 3 : 1);
                    foreach (var rival in new[] { active.Player, another })
                    {
                        Assert.True(rival.Hand.Remove(1));
                        rival.EnterLand(1);
                        Assert.True(rival.Hand.Remove(2));
                        if (extra)
                        {
                            rival.EnterLand(2);
                        }
                    }
                });
            }
            int library = owner.Player.Library.Length;
            active.Player.PlayOwnTurn();
            int gained = game.Turn == 2 ? 1 : extra ? 2 : 0;
            Assert.Equal(library - gained, owner.Player.Library.Length);
            Assert.Equal(extra ? 2 : 0, owner.Player.Mana.Treasure);
            Assert.Equal(game.Turn == 1 ? 40 : 43, owner.Life);
            turns++;
        });
        Assert.Equal(2, turns);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QueueTrigger_Alias_UsesConfiguredEventAndThreshold(bool stack)
    {
        const string line = "At the beginning of your end step, create a Treasure token for each opponent who drew three or more cards this turn.";
        var rules = Rules("Witness", new
        {
            line,
            requires = "artifact",
            when = "endStep",
            kind = "perOpponent",
            rewards = new[] { new { action = "treasure", watch = "draw", minimum = 3 } },
        });
        Run([Read("Witness", "Artifact", line, rules)], rules, stack, (game, pilot) =>
        {
            var player = game.Seats[0].Player;
            Deploy(player, 1);
            Act(pilot, () =>
            {
                game.Seats[1].Player.Draw(2);
                player.QueueTrigger(Trigger.EndStep);
                game.Seats[2].Player.Draw(4);
                player.ResolveTriggers();
            });
            Assert.Equal(1, player.Mana.Treasure);
        });
    }

    private const string Fire = "Lasting Tarfire";
    private const string FireText = "At the beginning of each end step, if you put a counter on a creature this turn, this enchantment deals 2 damage to each opponent.";
    private const string Oath = "Oath of Chandra";
    private const string OathText = "At the beginning of each end step, if a planeswalker entered the battlefield under your control this turn, Oath of Chandra deals 2 damage to each opponent.";

    [Theory]
    [InlineData(Fire, FireText)]
    [InlineData(Oath, OathText)]
    public void Read_EachEndStepDamage_RejectsDisabledAndUnboundLines(string name, string text)
    {
        var disabled = LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false }));
        Assert.Empty(Read(name, "Enchantment", text, disabled).Effects);
        Assert.Empty(Read(name, "Enchantment", text + " Draw a card.").Effects);
        Assert.Empty(Read(name, "Artifact", text).Effects);
        Assert.Empty(Read("Other", "Enchantment", text).Effects);
        Assert.Single(Read(name, "Enchantment", text).Effects);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void PlayOwnTurn_EntryOnRivalTurn_CreditsOnlyControllersEventAndResets(bool stack, bool walker)
    {
        var listener = walker ? Read(Oath, "Legendary Enchantment", OathText) : Read(Fire, "Enchantment", FireText);
        var piece = walker ? Read("Walker", "Planeswalker", "") : Read("Body", "Creature", "");
        var decks = TableTestDecks.Create();
        decks[0] = Deck([Blank], [listener]);
        decks[1] = Deck([Blank], [listener, piece]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, stackPilot: pilot);
        int turns = 0;
        game.Run(default, active =>
        {
            if (game.Turn > 2)
            {
                return;
            }
            var owner = game.Seats[1].Player;
            if (game.Turn == 1)
            {
                Deploy(active.Player, 1);
                Assert.True(owner.Hand.Remove(2));
                Act(pilot, () =>
                {
                    owner.Resolve(2);
                    var subject = Assert.Single(owner.Board);
                    if (!walker)
                    {
                        GoldfishEffects.AddPowerCounters(owner, subject, 1);
                    }
                    owner.RemoveFromBoard(subject);
                });
                // Earlier events count even when the listener entered later.
                Deploy(owner, 1);
            }

            active.Player.PlayOwnTurn();
            Assert.Equal(38, game.Seats[0].Life);
            Assert.Equal(40, game.Seats[1].Life);
            Assert.Equal(38, game.Seats[2].Life);
            turns++;
        });
        Assert.Equal(2, turns);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void PlayOwnTurn_InfectOrPhasingCounterOnRival_CreditsSourceController(bool stack, bool infect)
    {
        var slip = Read("Slip Out the Back", "Instant", "Put a +1/+1 counter on target creature. It phases out.");
        var decks = TableTestDecks.Create();
        var trigger = Read(Fire, "Enchantment", FireText);
        decks[0] = Deck([Blank], [trigger, slip]);
        decks[1] = Deck([Blank], [trigger, Read("Body", "Creature", "")]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, active =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var rival = game.Seats[1];
            Deploy(active.Player, 1);
            Deploy(rival.Player, 1);
            var victim = Deploy(rival.Player, 2);
            if (infect)
            {
                Assert.True(active.Player.Hand.Remove(2));
                var source = TableTestDecks.AddCreature(active, TableTestDecks.Creature("Venom", 1,
                    new Effect(EffectKind.Infect, Trigger.Resolution, 1)) with
                {
                    Toughness = 2,
                });
                source.Tapped = true;
                Act(pilot, () => TableCombat.DamagePermanent(active.Player, source, rival.Player, victim, 1));
                Assert.Equal(-1, victim.PowerCounters);
            }
            else
            {
                var target = new TableRemoval.Target(rival, victim, slip.TableInteraction, active);
                Assert.True(active.Player.Cast(2, free: true, target: target));
                Assert.Equal(1, victim.PowerCounters);
                Assert.DoesNotContain(victim, rival.Player.Board);
            }

            active.Player.PlayOwnTurn();
            Assert.Equal(40, active.Life);
            Assert.Equal(38, rival.Life);
            ran = true;
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void QueueTrigger_AliasRequiresACounterOnACreature(bool stack, bool creature)
    {
        string line = FireText.Replace("2 damage", "3 damage");
        var rules = Rules("Relay", new
        {
            line,
            requires = "enchantment",
            when = "eachEndStep",
            kind = "damageEachOpponent",
            @if = "youPutCounterOnCreature",
            count = 3,
        });
        Run([Read("Relay", "Enchantment", line, rules), Read("Body", creature ? "Creature" : "Artifact", "")],
            rules, stack, (game, pilot) =>
            {
                var owner = game.Seats[0].Player;
                Deploy(owner, 1);
                var piece = Deploy(owner, 2);
                Act(pilot, () =>
                {
                    GoldfishEffects.AddPowerCounters(owner, piece, 1);
                    owner.Fire(Trigger.EndStep);
                });
                Assert.Equal(creature ? 37 : 40, game.Seats[1].Life);
            });
    }

    private static GoldfishCardRules Rules(string name, params object[] abilities) =>
        LocalRules(JsonSerializer.Serialize(new { card = name, note = "Test.", abilities }));

    private static GoldfishCard Read(string name, string type, string text, GoldfishCardRules? rules = null)
    {
        var source = Card(name, type, text, "{2}", 2) with { Power = "2", Toughness = "2" };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = source, Quantity = 1 }], rules ?? GoldfishCardRules.Default);
        return Assert.Single(library);
    }

    private static GoldfishPlayer.Permanent Deploy(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        var card = player.Card(id);
        var permanent = new GoldfishPlayer.Permanent(card, id, -1, card.IsLand, false, card.Power);
        player.Board.Add(permanent);
        return permanent;
    }

    private static void Act(GoldfishStackPilot? pilot, Action action)
    {
        if (pilot is null)
        {
            action();
        }
        else
        {
            pilot.AdvanceTurnAction(action);
        }
    }

    private static void Run(GoldfishCard[] cards, GoldfishCardRules rules, bool stack, Action<TableGame, GoldfishStackPilot?> check,
        Action<TableGame, GoldfishStackPilot>? respond = null)
    {
        var owner = Deck([Blank], cards) with { CardRules = rules };
        GoldfishStackPilot? pilot = null;
        TableGame game = null!;
        bool active = false;
        pilot = stack ? new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (active)
                {
                    respond?.Invoke(game, pilot!);
                }
            },
        } : null;
        game = new TableGame([owner, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, _ =>
        {
            if (game.Turn == 1)
            {
                active = true;
                check(game, pilot);
                active = false;
                ran = true;
            }
        });
        Assert.True(ran);
    }
}
