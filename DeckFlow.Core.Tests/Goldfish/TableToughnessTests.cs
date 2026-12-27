using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;
using Permanent = DeckFlow.Core.Goldfish.GoldfishPlayer.Permanent;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exact toughness values for table creatures and modifiers.</summary>
public sealed class TableToughnessTests
{
    /// <summary>Printed toughness overrides power, and unknown toughness starts at base power.</summary>
    [Theory]
    [InlineData("6", 6)]
    [InlineData("*", 3)]
    [InlineData(null, 3)]
    public void ProfilesBaseToughnessAndTracksCounters(string? toughness, int expected)
    {
        GoldfishCard card = Profile(Card("Body", "Creature — Beast", "", "{3}", 3) with { Power = "3", Toughness = toughness })
            .Library.Single(card => card.Name == "Body");
        GoldfishPlayer player = Scripted().Seats[2].Player;
        var creature = new Permanent(card, -1, -1, false, false, card.Power);
        player.Board.Add(creature);

        Assert.Equal(expected, GoldfishEffects.Toughness(player, creature));
        GoldfishEffects.AddPowerCounters(player, creature, 2);
        creature.TemporaryPower += 5;
        Assert.Equal(10, GoldfishEffects.Power(player, creature));
        Assert.Equal(expected + 2, GoldfishEffects.Toughness(player, creature));
        GoldfishEffects.ApplyEffect(player, new Effect(EffectKind.Prowess, Trigger.NoncreatureCast, 1), creature);
        Assert.Equal(11, GoldfishEffects.Power(player, creature));
        Assert.Equal(expected + 3, GoldfishEffects.Toughness(player, creature));
    }

    /// <summary>Token toughness and separately worded team power and toughness bonuses are preserved.</summary>
    [Fact]
    public void TeamBuffsAndTokensUseTheirOwnToughness()
    {
        GoldfishDeck deck = Profile(
            Card("Tokens", "Sorcery", "Create two 1/3 white Soldier creature tokens.", "{3}", 3),
            Card("Banner", "Enchantment", "Creatures you control get +2/+0.", "{2}", 2),
            Card("Surge", "Instant", "Creatures you control get +1/+2 until end of turn.", "{1}", 1));
        GoldfishCard tokens = deck.Library.Single(card => card.Name == "Tokens");
        GoldfishCard banner = deck.Library.Single(card => card.Name == "Banner");
        GoldfishCard surge = deck.Library.Single(card => card.Name == "Surge");
        GoldfishPlayer player = Scripted().Seats[2].Player;
        player.Board.Add(new Permanent(banner, -1, -1, false, false, 0));

        GoldfishEffects.Apply(player, tokens, Trigger.Resolution, null);
        Permanent[] creatures = player.Board.Where(permanent => permanent.Creature).ToArray();
        Assert.Equal(2, creatures.Length);
        Assert.All(creatures, creature =>
        {
            Assert.Equal(3, GoldfishEffects.Power(player, creature));
            Assert.Equal(3, GoldfishEffects.Toughness(player, creature));
        });
        GoldfishEffects.Apply(player, surge, Trigger.Resolution, null);
        Assert.All(creatures, creature =>
        {
            Assert.Equal(4, GoldfishEffects.Power(player, creature));
            Assert.Equal(5, GoldfishEffects.Toughness(player, creature));
        });
        player.EndTurnState();
        Assert.All(creatures, creature => Assert.Equal(3, GoldfishEffects.Toughness(player, creature)));
    }

    /// <summary>Station enables creature toughness at the charged tier without treating charge as power counters.</summary>
    [Fact]
    public void ChargedSpacecraftUsesItsPrintedToughness()
    {
        GoldfishCard card = Profile(Card("Ship", "Artifact — Spacecraft",
                "Station (Tap a creature you control.)\n6+ | Flying", "{3}", 3) with
        { Power = "4", Toughness = "7" })
            .Library.Single(card => card.Name == "Ship");
        GoldfishPlayer player = Scripted().Seats[2].Player;
        var ship = new Permanent(card, -1, -1, false, false, card.Power);
        player.Board.Add(ship);

        Assert.False(ship.Creature);
        ship.Charge = 6;
        Assert.True(ship.Creature);
        Assert.Equal(4, GoldfishEffects.Power(player, ship));
        Assert.Equal(7, GoldfishEffects.Toughness(player, ship));
    }
}
