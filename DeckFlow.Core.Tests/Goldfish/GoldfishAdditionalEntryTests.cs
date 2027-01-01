using DeckFlow.Core.Goldfish;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishAdditionalEntryTests
{
    private const string Draw = "When this creature enters, draw a card.";
    private const string Search = "When this artifact enters, search your library for a basic land card, reveal it, put it into your hand, then shuffle.";

    [Theory]
    [InlineData(false, "Legendary Creature", 2)]
    [InlineData(true, "Legendary Creature", 2)]
    [InlineData(false, "Artifact Creature", 2)]
    [InlineData(true, "Artifact Creature", 2)]
    [InlineData(false, "Creature", 1)]
    [InlineData(true, "Creature", 1)]
    public void Cast_TriggeredDrawRepeats_EntryCountersOnlyOnce(bool stack, string type, int expected)
    {
        var creature = Read(type, Draw + "\nThis creature enters with two +1/+1 counters on it.");
        Assert.Single(creature.Effects, effect => effect.Kind == EffectKind.Draw);
        // The generic reader leaves this replacement unmodeled. Simulate an independent compiled instruction on its own line.
        creature = creature with
        {
            Effects = [.. creature.Effects, new Effect(EffectKind.SourceCounter, Trigger.Resolution, 2)],
            EffectLineIndexes = [.. creature.EffectLineIndexes, 1],
        };
        Play(creature, stack, player =>
        {
            int before = player.Library.Length;
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(expected, before - player.Library.Length);
            Assert.Equal(2, player.Board.Single(piece => piece.Id == 2).PowerCounters);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CopyAttacking_ArtifactCreatureToken_TriggersTwiceButCreatesOnlyOneCopy(bool stack)
    {
        Play(Read("Artifact Creature", Draw), stack, player =>
        {
            Assert.True(player.Cast(2, free: true));
            int before = player.Library.Length;
            var copy = player.CopyAttacking(player.Board.Single(piece => piece.Id == 2));
            ((TableGame.Seat)player.Driver).Game.StackPilot?.FinishModelAction();
            Assert.Equal(2, before - player.Library.Length);
            Assert.Same(copy, player.Board.Single(piece => piece.Id < 0));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_EntrySearch_ChoosesFromUpdatedLibraryForEachTrigger(bool stack)
    {
        var artifact = Read("Artifact", Search);
        Assert.NotNull(artifact.Search);
        Play(artifact, stack, player =>
        {
            Assert.True(player.Cast(2, free: true));
            int[] lands = player.Hand.Where(id => player.Card(id).IsBasicLand).ToArray();
            Assert.Equal(2, lands.Length);
            Assert.NotEqual(lands[0], lands[1]);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_SpellResolution_NoAdditionalDraw(bool stack)
    {
        Play(Read("Sorcery", "Draw a card."), stack, player =>
        {
            int before = player.Library.Length;
            Assert.True(player.Cast(2, free: true));
            Assert.Equal(1, before - player.Library.Length);
        });
    }

    [Theory]
    [InlineData("Artifact", Search)]
    [InlineData("Artifact Creature", Draw)]
    public void Cast_AfterEntryBeforeResolution_RemovingBothSourcesKeepsBothTriggers(string type, string text)
    {
        Action? response = null;
        Play(Read(type, text), true, player =>
        {
            int before = player.Library.Length;
            response = () =>
            {
                if (player.Board.Find(piece => piece.Id == 2) is not { } entrant)
                {
                    return;
                }
                response = null;
                Assert.Equal(before, player.Library.Length);
                player.RemoveFromBoard(entrant);
                player.RemoveFromBoard(player.Board.Single(piece => piece.Id == 1));
            };
            player.Cast(2, free: true);
            Assert.Null(response);
            Assert.Equal(2, before - player.Library.Length);
        }, () => response?.Invoke());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CommanderTrigger_LegendaryCommander_RepeatsEntryButNotAttack(bool stack)
    {
        var listener = Read("Artifact", "Whenever a commander you control enters or attacks, draw a card.");
        Assert.Equal(Trigger.CommanderEntersOrAttacks, Assert.Single(listener.Effects).Trigger);
        Play(listener, stack, player =>
        {
            Assert.True(player.Cast(2, free: true));
            int before = player.Library.Length;
            Assert.True(player.Cast(0, free: true));
            Assert.Equal(2, before - player.Library.Length);
            player.FireAttackTriggers(player.Board.Single(piece => piece.Id == 0));
            ((TableGame.Seat)player.Driver).Game.StackPilot?.FinishModelAction();
            Assert.Equal(3, before - player.Library.Length);
        }, commander: Read("Legendary Creature", "Haste"));
    }

    [Theory]
    [InlineData(false, "Artifact Land", 2)]
    [InlineData(true, "Artifact Land", 2)]
    [InlineData(false, "Legendary Land", 2)]
    [InlineData(true, "Legendary Land", 2)]
    [InlineData(false, "Land", 1)]
    [InlineData(true, "Land", 1)]
    public void Landfall_ArtifactOrLegendaryLand_RepeatsOnlyEligibleTriggers(bool stack, string type, int expected)
    {
        var listener = TableTestDecks.Creature("Observer", 1, new Effect(EffectKind.Draw, Trigger.Landfall, 1));
        Play(listener, stack, player =>
        {
            Assert.True(player.Cast(2, free: true));
            int before = player.Library.Length;
            Assert.True(player.Hand.Remove(3));
            player.EnterLand(3);
            ((TableGame.Seat)player.Driver).Game.StackPilot?.FinishModelAction();
            Assert.Equal(expected, before - player.Library.Length);
        }, land: Read(type, "{T}: Add {C}."));
    }

    [Theory]
    [InlineData(false, "Artifact Creature", 2)]
    [InlineData(true, "Artifact Creature", 2)]
    [InlineData(false, "Creature", 1)]
    [InlineData(true, "Creature", 1)]
    public void CopyAttacking_EntryAndUpkeepTrigger_RepeatsEntryOnly(bool stack, string type, int expected)
    {
        var creature = Read(type, "When this creature enters and at the beginning of your upkeep, draw a card.");
        Assert.Equal(Trigger.EntersAndUpkeep, Assert.Single(creature.Effects).Trigger);
        Play(creature, stack, player =>
        {
            Assert.True(player.Cast(2, free: true));
            int before = player.Library.Length;
            player.CopyAttacking(player.Board.Single(piece => piece.Id == 2));
            ((TableGame.Seat)player.Driver).Game.StackPilot?.FinishModelAction();
            Assert.Equal(expected, before - player.Library.Length);

            // One upkeep trigger each for the original and its copy.
            before = player.Library.Length;
            player.Fire(Trigger.TurnStart);
            ((TableGame.Seat)player.Driver).Game.StackPilot?.FinishModelAction();
            Assert.Equal(2, before - player.Library.Length);
        });
    }

    private static GoldfishCard Read(string type, string text) =>
        Profile(Card("Sample", type, text, "{2}", 2)).Library.Single(card => card.Name == "Sample");

    private static void Play(GoldfishCard card, bool stack, Action<GoldfishPlayer> act, Action? response = null,
        GoldfishCard? commander = null, GoldfishCard? land = null)
    {
        var decks = TableTestDecks.Create();
        decks[0] = Deck([commander ?? Blank],
            [GoldfishStaticGrantTests.EntrySource, card, land ?? Blank, .. Enumerable.Repeat(Blank, 9), Land, Land, Land]);
        var pilot = stack ? new GoldfishStackPilot { UseCardModels = true, BeforePriority = _ => response?.Invoke() } : null;
        var game = new TableGame(decks, 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        game.Run(default, active =>
        {
            if (game.Turn == 1)
            {
                Assert.True(active.Player.Cast(1, free: true));
                act(active.Player);
                Assert.Null(pilot?.StopReason);
            }
        });
    }
}
