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
