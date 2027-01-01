using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;
using static DeckFlow.Core.Tests.Goldfish.TableTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Checks the selected modes and riders for table answers.</summary>
public sealed class InteractionCardModelTests
{
    /// <summary>Rapid Hybridization replaces a destroyed creature with the correct body.</summary>
    [Fact]
    public void Resolve_RapidHybridization_ReplacesCreature()
    {
        var game = Scripted();
        var owner = game.Seats[0];
        var target = AddCreature(owner, Creature("Large", 8));
        var answer = "Destroy target creature. It can't be regenerated. That creature's controller creates a 3/3 green Frog Lizard creature token.";
        var removal = GoldfishRemovalProfileTests.Read("Rapid Hybridization", answer).TableInteraction;
        new TableRemoval.Target(owner, target, removal, game.Seats[1]).Resolve();
        Assert.Equal(3, Assert.Single(owner.Player.Board).Power);
        Assert.True(target.Removed);
    }

    /// <summary>Serum Snare removes the target and proliferates only for cheap targets.</summary>
    [Theory]
    [InlineData(3, 2)]
    [InlineData(4, 1)]
    public void Resolve_SerumSnare_ChecksManaValue(int value, int counters)
    {
        var game = Scripted();
        var owner = game.Seats[0];
        var caster = game.Seats[1];
        var listener = AddCreature(caster, Creature("Listener", 1));
        listener.PowerCounters = 1;
        var target = AddCreature(owner, Creature("Target", 1) with { ManaValue = value });
        var text = "Return target nonland permanent to its owner's hand. If that permanent had mana value 3 or less, proliferate.";
        var removal = GoldfishRemovalProfileTests.Read("Serum Snare", text).TableInteraction;
        new TableRemoval.Target(owner, target, removal, caster).Resolve();
        Assert.True(target.Removed);
        Assert.Equal(counters, listener.PowerCounters);
    }

    /// <summary>Phasing preserves the same battlefield object and its newly gained counter.</summary>
    [Fact]
    public void Resolve_SlipOutTheBack_RestoresCreatureAtOwnersUntap()
    {
        var game = Scripted();
        var owner = game.Seats[0];
        var target = AddCreature(owner, Creature("Target", 2));
        var text = "Put a +1/+1 counter on target creature. It phases out.";
        var removal = GoldfishRemovalProfileTests.Read("Slip Out the Back", text).TableInteraction;
        new TableRemoval.Target(owner, target, removal, game.Seats[1]).Resolve();
        Assert.Empty(owner.Player.Board);
        TableGame.ReturnPhasedCreatures(game.Seats[1]);
        Assert.Empty(owner.Player.Board);
        TableGame.ReturnPhasedCreatures(owner);
        Assert.Same(target, Assert.Single(owner.Player.Board));
        Assert.Equal(1, target.PowerCounters);
        Assert.False(target.Removed);
    }

    /// <summary>Both stack answers can stop an active permanent spell.</summary>
    [Theory]
    [InlineData("Reverse the Polarity", "Choose one —\n• Counter all other spells.")]
    [InlineData("Bilbo's Gambit", "Return target spell to its owner's hand.")]
    public void Matches_StackAnswer_SupportsPermanentSpells(string name, string text)
    {
        var answer = Interaction(text) with { Name = name };
        Assert.True(TableCounterspell.Matches(answer, Creature("Target", 2)));
    }
}
