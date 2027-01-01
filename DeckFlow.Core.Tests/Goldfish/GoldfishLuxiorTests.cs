using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks counter equipment across targeted attachments and simultaneous departures.</summary>
public sealed class GoldfishLuxiorTests
{
    private const string Name = "Luxior, Giada's Gift";
    private const string Alias = "Loaned Sword";
    private const string Bonus = "Equipped creature gets +1/+1 for each counter on it.";
    private const string Animate = "Equipped permanent isn't a planeswalker and is a creature in addition to its other types.";
    private const string Reminder = " (Loyalty abilities can still be activated.)";
    private static GoldfishCard Walker => Blank with
    {
        Name = "Guest",
        IsPermanent = true,
        IsPlaneswalker = true,
        StartingLoyalty = 3,
    };

    internal static GoldfishCard ReadEquipment() => Read(GoldfishCardRules.Default);

    [Theory]
    [InlineData("bounce", false)]
    [InlineData("bounce", true)]
    [InlineData("destroy", false)]
    [InlineData("destroy", true)]
    [InlineData("exile", false)]
    [InlineData("exile", true)]
    public void Depart_BothEquipmentAndZeroLoyaltyHost_ChangesZonesExactlyOnce(string action, bool reverse)
    {
        var equipment = Blank with { Name = "Gear", IsPermanent = true, Types = CardType.Artifact | CardType.Equipment };
        // The pilot tracks graveyard identities even without a recovery or descend listener.
        var pilot = new GoldfishStackPilot { UseCardModels = true };
        Run(reverse ? [Walker, equipment] : [equipment, Walker], pilot, seat =>
        {
            var player = seat.Player;
            var gear = player.Board[reverse ? 1 : 0];
            var host = player.Board[reverse ? 0 : 1];
            gear.AttachTo(host, animateWithCounters: true);
            host.Charge = 1;
            host.LoyaltyCounters = 0;
            Assert.Equal(1, GoldfishEffects.Toughness(player, host));
            if (action == "bounce")
            {
                Assert.True(player.ReturnNonlandsToHand());
            }
            else
            {
                seat.Sweep(new(TableRemoval.Kind.Sweep, TableRemoval.Victims.Nonland, Exile: action == "exile"));
            }
            Assert.Empty(player.Board);
            Assert.Empty(host.AttachedEquipment);
            Assert.Null(gear.EquippedCreature);
            foreach (int id in new[] { 1, 2 })
            {
                Assert.Equal(action == "bounce" ? 1 : 0, player.Hand.Count(item => item == id));
                Assert.Equal(action == "destroy" ? 1 : 0, player.Graveyard.Count(item => item == id));
            }
        });
    }

    [Theory]
    [InlineData("none")]
    [InlineData("remove")]
    [InlineData("replace")]
    [InlineData("shroud")]
    public void Activate_DiscountedEquip_RespondsAfterPaymentAndRechecksTheSameObject(string response)
    {
        GoldfishPlayer? player = null;
        Permanent? host = null;
        bool responded = false;
        var pilot = new GoldfishStackPilot
        {
            UseCardModels = true,
            BeforePriority = _ =>
            {
                if (responded || player is null || host is null)
                {
                    return;
                }
                responded = true;
                Assert.Equal(0, player.Mana.Available);
                Assert.False(host.Creature);
                if (response == "replace")
                {
                    player.ReturnToHand(host);
                    Deploy(player, 2);
                }
                else if (response == "remove")
                {
                    player.Remove(player.Board[0]);
                }
                else if (response == "shroud")
                {
                    host.AnimatedBasePower = 1;
                    player.Board[2].AttachTo(host);
                }
            },
        };
        var shroud = Blank with
        {
            IsPermanent = true,
            Types = CardType.Artifact,
            Effects = [new Effect(EffectKind.EquippedHasteShroud, Trigger.Continuous, 1)],
        };
        Run([ReadEquipment(), Walker, shroud], pilot, seat =>
        {
            player = seat.Player;
            var gear = player.Board[0];
            host = player.Board[1];
            player.Mana.Float(new Mana(ManaColor.Colorless, 1));
            player.Policy.Activate();
            Assert.True(responded);
            Assert.Equal(0, player.Mana.Available);
            Assert.Equal(response == "none", host.AnimatedByCounterEquipment);
            Assert.Equal(response == "none", gear.EquippedCreature == host);
            Assert.False(new TableRemoval.Interaction(TableRemoval.Kind.Targeted, TableRemoval.Victims.Planeswalker)
                .Matches(seat, host) && host.AnimatedByCounterEquipment);
            if (response == "replace")
            {
                Assert.False(player.Board.Single(p => p.Id == 2).Creature);
            }
            player = null;
        });
        Assert.Null(pilot.StopReason);
    }

    [Theory]
    [InlineData("original", 1)]
    [InlineData("renamed", 2)]
    [InlineData("disabled", 0)]
    [InlineData("stale", 0)]
    public void Activate_CounterGear_RequiresThePrintedGrantAndBothCosts(string mode, int spent)
    {
        var rules = mode switch
        {
            "disabled" => LocalRules($$"""{"card":"{{Name}}","enabled":false}"""),
            "renamed" => LocalGear(),
            _ => GoldfishCardRules.Default,
        };
        var gear = Read(rules, mode == "renamed", stale: mode == "stale");
        var deck = Deck([Blank], [gear, Walker]) with { CardRules = rules };
        var player = new GoldfishGame(deck, null, 1, 0, new GoldfishStatistics(),
            new GoldfishScript { KeepDeckOrder = true, KeepOpeningHand = true }).Player!;
        player.Open();
        Deploy(player, 1);
        Deploy(player, 2);
        var host = player.Board[1];
        player.Mana.Float(new Mana(ManaColor.Colorless, 4));
        player.Policy.Activate();
        player.Policy.Activate();
        Assert.Equal(4 - spent, player.Mana.Available);
        Assert.Equal(spent != 0, host.Creature);
        if (spent != 0)
        {
            Assert.Equal(3, GoldfishEffects.Power(player, host));
            host.Charge++;
            GoldfishEffects.AddPowerCounters(player, host, 1);
            Assert.Equal(6, GoldfishEffects.Toughness(player, host));
            Assert.False(host.HasProtectiveEquipment);
            player.Remove(player.Board[0]);
            Assert.False(host.Creature);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Detach_WearerDependsOnGrant_ChecksToughnessAndLoyalty(bool animateEquipment, bool walker)
    {
        var bearer = walker ? Walker : Blank with
        {
            Name = "Bear",
            IsPermanent = true,
            IsCreature = true,
            Power = 2,
            Toughness = 2,
        };
        Run([ReadEquipment(), bearer], null, seat =>
        {
            var player = seat.Player;
            var gear = player.Board[0];
            var host = player.Board[1];
            gear.AttachTo(host, animateWithCounters: true);
            host.PowerCounters = walker ? 0 : -2;
            host.Charge = walker ? 2 : 0;
            host.LoyaltyCounters = 0;
            Assert.Equal(2, GoldfishEffects.Toughness(player, host));
            if (animateEquipment)
            {
                GoldfishEffects.ApplyEffect(player, new Effect(EffectKind.AnimateArtifacts, Trigger.Resolution, 3), null);
                Assert.True(gear.Creature);
            }
            else
            {
                player.Remove(gear);
            }
            Assert.Null(gear.EquippedCreature);
            Assert.True(host.Removed);
        });
    }

    [Fact]
    public void Activate_OrdinaryCounteredCreature_PaysCreatureEquipCost()
    {
        Run([ReadEquipment(), Blank with { Name = "Bear", IsPermanent = true, IsCreature = true, Power = 2, Toughness = 2 }],
            null, seat =>
            {
                var player = seat.Player;
                var host = player.Board[1];
                GoldfishEffects.AddPowerCounters(player, host, 1);
                player.Mana.Float(new Mana(ManaColor.Colorless, 2));
                player.Policy.Activate();
                Assert.Null(player.Board[0].EquippedCreature);
                player.Mana.Float(new Mana(ManaColor.Colorless, 1));
                player.Policy.Activate();
                Assert.Same(host, player.Board[0].EquippedCreature);
                Assert.Equal(0, player.Mana.Available);
                Assert.Equal(4, GoldfishEffects.Power(player, host));
            });
    }

    [Fact]
    public void Activate_TwoCounterGrants_SecondUsesCreatureCostAndBonusesStack()
    {
        Run([ReadEquipment(), Read(LocalGear(), renamed: true), Walker], null, seat =>
        {
            var player = seat.Player;
            var first = player.Board[0];
            var second = player.Board[1];
            var host = player.Board[2];
            player.Mana.Float(new Mana(ManaColor.Colorless, 4));
            player.Policy.Activate();
            Assert.Equal(0, player.Mana.Available);
            Assert.Equal(6, GoldfishEffects.Power(player, host));
            Assert.Equal(2, host.AttachedEquipment.Count);
            player.Remove(first);
            Assert.True(host.Creature);
            Assert.Equal(3, GoldfishEffects.Toughness(player, host));
            player.Remove(second);
            Assert.False(host.Creature);
        });
    }

    [Fact]
    public void Read_CounterGear_RejectsUnpairedActivation() =>
        Assert.Throws<InvalidDataException>(() => LocalGear(omitAnimation: true));

    private static GoldfishCard Read(GoldfishCardRules rules, bool renamed = false, bool stale = false)
    {
        string cost = renamed ? "{2}" : "{1}";
        string text = $"{Bonus}\n{Animate}{Reminder}\nEquip planeswalker {cost}\nEquip {(stale ? "{5}" : "{3}")}";
        var data = Card(renamed ? Alias : Name, "Legendary Artifact — Equipment", text, "{1}", 1);
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = data, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static GoldfishCardRules LocalGear(bool omitAnimation = false)
    {
        string animation = omitAnimation ? "" : $$"""
            {"line":"{{Animate}}","kind":"equippedCreature","requires":"artifactEquipment","when":"continuous"},
            """;
        return LocalRules($$"""
            {"card":"{{Alias}}","note":"Animate and count counters.","abilities":[
              {"line":"{{Bonus}}","kind":"equippedCounterBonus","requires":"artifactEquipment","when":"continuous"},
              {{animation}}
              {"line":"Equip planeswalker {2}","kind":"equipPlaneswalker","requires":"artifactEquipment","when":"activation","cost":"{2}"},
              {"line":"Equip {3}","kind":"equip","requires":"artifactEquipment","when":"activation","cost":"{3}"}
            ]}
            """);
    }

    private static void Run(GoldfishCard[] cards, GoldfishStackPilot? pilot, Action<TableGame.Seat> check)
    {
        var deck = Deck([Blank], cards);
        var game = new TableGame([deck, Deck([Blank], []), Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn != 1)
            {
                return;
            }
            for (int id = 1; id <= cards.Length; id++)
            {
                Deploy(seat.Player, id);
            }
            check(seat);
            ran = true;
        });
        Assert.True(ran);
    }

    private static void Deploy(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        player.Resolve(id);
    }
}
