using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishEquipmentTests
{
    private const string Greaves = "Lightning Greaves";
    private const string Boots = "Swiftfoot Boots";
    private const string GreavesText = "Equipped creature has haste and shroud. (It can't be the target of spells or abilities.)\nEquip {0}";
    private const string BootsText = "Equipped creature has hexproof and haste. (It can't be the target of spells or abilities your opponents control. It can attack and {T} no matter when it came under your control.)\nEquip {1} ({1}: Attach to target creature you control. Equip only as a sorcery.)";
    private const string Local = "Local Sandals";
    private const string GrantRule = """
        {"line":"Equipped creature has haste and shroud.","requires":"artifactEquipment","when":"continuous","kind":"equippedHaste","protection":"shroud"}
        """;
    private const string EquipRule = """
        {"line":"Equip {2}","requires":"artifactEquipment","when":"activation","kind":"equip","cost":"{2}"}
        """;
    private static GoldfishCard Hero => Creature("Hero", 3) with { IsLegendary = true };

    [Theory]
    [InlineData(Greaves)]
    [InlineData(Boots)]
    public void EndTurnState_PermanentCreature_KeepsEquipmentAndProtection(string name)
    {
        var player = Open(GoldfishCardRules.Default, Printed(name, GoldfishCardRules.Default), Hero);
        var equipment = player.Board[0];
        var creature = player.Board[1];
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        player.Policy.Activate();
        Assert.Same(creature, equipment.EquippedCreature);

        player.EndTurnState();

        Assert.Same(creature, equipment.EquippedCreature);
        Assert.True(TableProtection.IsActive(player, creature));
    }

    [Fact]
    public void SlipCreature_WearingBoots_PhasesAndReturnsTogether()
    {
        var deck = Deck([Blank], [Printed(Boots, GoldfishCardRules.Default), Hero]);
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var seat = game.Seats[0];
        var player = seat.Player;
        player.Open();
        Deploy(player, 1);
        Deploy(player, 2);
        var equipment = player.Board[0];
        var creature = player.Board[1];
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        player.Policy.Activate();
        Assert.Same(creature, equipment.EquippedCreature);

        game.SlipCreature(seat, creature);
        Assert.Empty(player.Board);
        TableGame.ReturnPhasedCreatures(seat);

        Assert.Contains(equipment, player.Board);
        Assert.Contains(creature, player.Board);
        Assert.Same(creature, equipment.EquippedCreature);
        Assert.True(TableProtection.IsActive(player, creature));
    }

    [Theory]
    [InlineData(Greaves, false)]
    [InlineData(Boots, true)]
    public void Activate_PrintedEquipment_GrantsHasteAndHonorsOwnTargeting(string name, bool mayTarget)
    {
        var equipment = Printed(name, GoldfishCardRules.Default);
        var player = Open(GoldfishCardRules.Default, equipment, Hero, Land with { Name = "Minamo, School at Water's Edge", IsLegendary = true });
        var target = player.Board[1];
        var land = player.Board[2];
        Assert.False(player.Ready(target));
        Assert.False(TableProtection.IsActive(player, target));
        if (name == Boots)
        {
            player.Tap(land);
            player.Policy.Activate();
            Assert.False(player.Ready(target));
            land.Tapped = false;
            player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        }
        player.Policy.Activate();

        Assert.True(player.Ready(target));
        Assert.True(TableProtection.IsActive(player, target));
        Assert.False(TableProtection.IsIndestructible(player, target));
        Assert.Equal(mayTarget, GoldfishCounterEngineCards.CanTargetForCounter(land, target));
        player.Mana.Float(new Mana(ManaColor.Blue, 1));
        var choice = new GoldfishPlayer.LandActivationChoice(land, land.Card.LandActivation!, null, null, target);
        Assert.Equal(mayTarget, player.PayLandActivation(choice, spend: false));
        player.Remove(player.Board[0]);
        Assert.False(player.Ready(target));
        Assert.False(TableProtection.IsActive(player, target));
        Assert.True(GoldfishCounterEngineCards.CanTargetForCounter(land, target));
    }

    [Theory]
    [InlineData(Greaves)]
    [InlineData(Boots)]
    public void Activate_DisabledPrintedEquipment_NoGrantOrPayment(string name)
    {
        var rules = LocalRules($$"""{"card":"{{name}}","enabled":false}""");
        var player = Open(rules, Printed(name, rules), Hero);
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        player.Policy.Activate();
        Assert.False(player.Ready(player.Board[1]));
        Assert.False(TableProtection.IsActive(player, player.Board[1]));
        Assert.Equal(1, player.Mana.Available);
    }

    [Fact]
    public void Attach_RestrictedScriptedPilot_RejectsSparseEquipment()
    {
        var equipment = Blank with { Name = Greaves, Types = CardType.Artifact | CardType.Equipment, IsPermanent = true };
        var deck = Deck([Blank], [equipment]);
        var error = Assert.Throws<NotSupportedException>(() =>
            new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
                new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: new GoldfishStackPilot()));
        Assert.Contains(Greaves, error.Message);
    }

    [Theory]
    [InlineData(Greaves, false)]
    [InlineData(Boots, true)]
    public void Resolve_OwnTargetedRemoval_RechecksGrantedProtection(string name, bool legal)
    {
        var deck = Deck([Blank], [Printed(name, GoldfishCardRules.Default), Hero]);
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true });
        var seat = game.Seats[0];
        var player = seat.Player;
        player.Open();
        Deploy(player, 1);
        Deploy(player, 2);
        var creature = player.Board[1];
        var removal = new TableRemoval.Interaction(TableRemoval.Kind.Targeted, TableRemoval.Victims.Creature);
        var target = new TableRemoval.Target(seat, creature, removal, seat);
        Assert.True(removal.Matches(seat, creature, seat));
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        player.Policy.Activate();
        Assert.Equal(legal, removal.Matches(seat, creature, seat));
        Assert.False(removal.Matches(seat, creature, game.Seats[1]));
        Assert.True((removal with { Kind = TableRemoval.Kind.Sweep }).Matches(seat, creature, game.Seats[1]));
        target.Resolve();
        Assert.Equal(legal, creature.Removed);
    }

    [Fact]
    public void Remove_WearerReplacedByNewObject_DetachesEquipment()
    {
        var player = Open(GoldfishCardRules.Default, Printed(Greaves, GoldfishCardRules.Default), Hero);
        var source = player.Board[0];
        var target = player.Board[1];
        player.Policy.Activate();
        Assert.Same(target, source.EquippedCreature);
        // A transform by exile marks the old object removed without putting it in the graveyard.
        player.Board.Remove(target);
        target.Removed = true;
        Assert.Null(source.EquippedCreature);
    }

    [Fact]
    public void ResolveSpock_PhasedWearer_KeepsEquipmentUntilItLosesItsCreatureTier()
    {
        var ship = GoldfishStationTests.Ship() with { Name = "U.S.S. Defiant, Mirror Migrant" };
        var player = Open(GoldfishCardRules.Default, Printed(Greaves, GoldfishCardRules.Default), ship);
        player.UpkeepSpock();
        var equipment = player.Board[0];
        var target = player.Board[1];
        target.Charge = 5;
        player.Policy.Activate();
        Assert.Same(target, equipment.EquippedCreature);

        player.ResolveSpock(target.Id, target);
        Assert.Empty(player.Board);
        player.UpkeepSpock();
        Assert.Contains(equipment, player.Board);
        Assert.Same(target, equipment.EquippedCreature);
        target.Charge--;
        Assert.Null(equipment.EquippedCreature);
        target.Charge++;
        Assert.False(TableProtection.IsActive(player, target));
    }

    [Fact]
    public void Activate_AnimatedEquipment_DetachesUntilEquippedAgain()
    {
        var player = Open(GoldfishCardRules.Default, Printed(Greaves, GoldfishCardRules.Default), Hero);
        var source = player.Board[0];
        var target = player.Board[1];
        player.Policy.Activate();
        Assert.True(player.Ready(target));
        source.AnimatedBasePower = 2;
        player.Policy.Activate();
        Assert.False(player.Ready(target));
        source.AnimatedBasePower = null;
        Assert.False(player.Ready(target));
        player.Policy.Activate();
        Assert.True(player.Ready(target));
    }

    [Fact]
    public void Activate_TwoSparseEquipment_SupportsIndependentAttachmentsAndReentry()
    {
        var sparse = Blank with { Name = Greaves, Types = CardType.Artifact | CardType.Equipment, IsPermanent = true };
        var player = Open(GoldfishCardRules.Default, sparse, sparse with { Name = Boots }, Hero, Creature("Second", 2));
        var first = player.Board[2];
        var second = player.Board[3];
        player.Mana.Float(new Mana(ManaColor.Colorless, 3));
        player.Policy.Activate();
        player.Policy.Activate();
        Assert.Equal(2, player.Mana.Available);
        Assert.True(player.Ready(first));
        Assert.True(player.Ready(second));
        Assert.False(GoldfishCounterEngineCards.CanTargetForCounter(player.Board[1], first));
        Assert.True(GoldfishCounterEngineCards.CanTargetForCounter(player.Board[1], second));

        player.Remove(player.Board[0]);
        Assert.False(player.Ready(first));
        Assert.True(player.Ready(second));
        player.Remove(second);
        Assert.False(TableProtection.IsActive(player, second));
        player.Resolve(4);
        var returned = player.Board[^1];
        Assert.NotSame(second, returned);
        Assert.False(player.Ready(returned));
        Assert.False(TableProtection.IsActive(player, returned));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("source")]
    [InlineData("target")]
    public void Activate_StackPaysBeforePriority_RechecksBothObjectsOnResolution(string remove)
    {
        var deck = Deck([Blank], [Printed(Boots, GoldfishCardRules.Default), Hero]);
        GoldfishPlayer? active = null;
        bool responded = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (active is not { } player || responded)
                {
                    return;
                }
                responded = true;
                Assert.Equal(0, player.Mana.Available);
                Assert.False(player.Ready(player.Board[1]));
                Assert.False(TableProtection.IsActive(player, player.Board[1]));
                if (remove != "none")
                {
                    player.Remove(player.Board[remove == "source" ? 0 : 1]);
                }
            },
        };
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            var player = seat.Player;
            Deploy(player, 1);
            Deploy(player, 2);
            var target = player.Board[1];
            player.Mana.Float(new Mana(ManaColor.Colorless, 1));
            active = player;
            player.Policy.Activate();
            active = null;
            Assert.True(responded);
            Assert.Equal(remove == "none", player.Ready(target));
            Assert.Equal(remove == "none", TableProtection.IsActive(player, target));
            Assert.Equal(0, player.Mana.Available);
        });
        Assert.True(responded);
    }

    [Fact]
    public void Activate_LocalEquipment_RequiresExactPrintedManaAndDoesNotReequipSameCreature()
    {
        var rules = LocalEquipment(GrantRule, EquipRule);
        var player = Open(rules, Printed(Local, rules), Hero);
        var creature = player.Board[1];
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        player.Policy.Activate();
        Assert.False(player.Ready(creature));
        Assert.Equal(1, player.Mana.Available);
        player.Mana.Float(new Mana(ManaColor.Colorless, 3));
        player.Policy.Activate();
        player.Policy.Activate();
        Assert.Equal(2, player.Mana.Available);
        Assert.True(player.Ready(creature));
        Assert.False(GoldfishCounterEngineCards.CanTargetForCounter(player.Board[0], creature));
    }

    [Theory]
    [InlineData("Shroud")]
    [InlineData("Protection from artifacts")]
    public void Activate_ProtectedCreature_DoesNotSpendEquipMana(string text)
    {
        var player = Open(GoldfishCardRules.Default, Printed(Boots, GoldfishCardRules.Default), Hero with { OracleText = text });
        player.Mana.Float(new Mana(ManaColor.Colorless, 1));
        player.Policy.Activate();
        Assert.False(player.Ready(player.Board[1]));
        Assert.Equal(1, player.Mana.Available);
    }

    [Fact]
    public void Load_IncompleteOrContradictoryGrant_RejectsDefinition()
    {
        Assert.Throws<InvalidDataException>(() => LocalEquipment(GrantRule));
        Assert.Throws<InvalidDataException>(() => LocalEquipment(EquipRule));
        Assert.Throws<InvalidDataException>(() => LocalEquipment(GrantRule.Replace("\"shroud\"", "\"hexproof\""), EquipRule));
        Assert.Throws<InvalidDataException>(() => LocalEquipment(GrantRule, EquipRule.Replace("Equip {2}", "Equip {3}")));
        var rules = LocalEquipment(GrantRule, EquipRule);
        Assert.Throws<InvalidDataException>(() => Printed(Local, rules, type: "Artifact"));
        Assert.Throws<InvalidDataException>(() => Printed(Local, rules, text: "Equipped creature has haste and shroud.\nEquip {1}"));
    }

    private static GoldfishCardRules LocalEquipment(params string[] abilities) => LocalRules($$"""
        { "card":"Local Sandals", "note":"Grant haste and shroud.", "abilities":[{{string.Join(",", abilities)}}] }
        """);

    private static GoldfishCard Printed(string name, GoldfishCardRules rules, string type = "Artifact — Equipment", string? text = null)
    {
        text ??= name switch
        {
            Boots => BootsText,
            Greaves => GreavesText,
            _ => "Equipped creature has haste and shroud.\nEquip {2}",
        };
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Captain", "Legendary Creature", ""), Quantity = 1, IsCommander = true },
            new DeckCardEntry { Card = Card(name, type, text, "{2}", 2), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return Assert.Single(deck.Library, card => card.Name == name);
    }

    private static GoldfishPlayer Open(GoldfishCardRules rules, params GoldfishCard[] cards)
    {
        var deck = Deck([Blank], cards) with { CardRules = rules };
        var script = new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(), script).Player!;
        player.Open();
        for (int id = 1; id <= cards.Length; id++)
        {
            Deploy(player, id);
        }
        return player;
    }

    private static void Deploy(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        if (player.Card(id).IsLand)
        {
            player.EnterLand(id);
        }
        else
        {
            player.Resolve(id);
        }
    }
}
