using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckCardEntry = DeckFlow.Core.Manabase.DeckCardEntry;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishSimulatorTests;
using static DeckFlow.Core.Tests.Goldfish.TableAnswerTestDecks;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishSpacecraftSupportTests
{
    private const string Grant = "Artifact creatures you control have \"Whenever this creature deals combat damage to a player, you may pay {1}. If you do, create a 1/1 colorless Borg artifact creature token.\"";
    private const string Search = "Search your library for an Aura, Equipment, or Spacecraft card, reveal it, put it into your hand, then shuffle.";
    private const string Recast = "Beam me up {3}{W}";
    private const string Evasion = "{3}, {T}: Target creature you control can't be blocked this turn.";
    private const string Top = "Once during each of your turns, you may cast an artifact spell from the top of your library.";
    private const string Charge = "Spacecraft you control enter with two additional charge counters on them.";

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void CombatDamage_GrantedToArtifactCreatures_PaysOncePerSourceOnly(bool stack, bool local, bool disabled)
    {
        var source = Read("Antagonist Incorporator", "Artifact Creature — Borg", Grant, "{1}{W}", local, disabled,
            new
            {
                line = Grant,
                requires = "artifactCreature",
                when = "artifactCreatureCombatDamage",
                kind = "createArtifactCreature",
                cost = "{1}",
                subtype = "Borg",
                power = 1,
                toughness = 1
            });
        Run([source, source, Island, Island, Island], stack, (table, owner) =>
        {
            var attacker = Deploy(owner, 1);
            Deploy(owner, 2);
            // Count untapped sources because unspent floating mana expires at the step boundary.
            for (int id = 3; id <= 5; id++)
            {
                Assert.True(owner.Hand.Remove(id));
                owner.EnterLand(id);
            }
            void Hit()
            {
                owner.QueueCombatDamage(attacker, 2);
                owner.ResolveTriggers();
            }
            if (table.StackPilot is { } pilot)
            {
                pilot.AdvanceTurnAction(Hit, GoldfishStackPilot.TurnStep.CombatDamage);
            }
            else
            {
                Hit();
            }
            Assert.Equal(disabled ? 3 : 1, owner.Mana.Available);
            var tokens = owner.Board.Where(piece => piece.Id < 0).ToArray();
            Assert.Equal(disabled ? 0 : 2, tokens.Length);
            Assert.All(tokens, token =>
            {
                Assert.True(token.Creature && token.Artifact);
                Assert.True(token.Card.HasCreatureSubtype("Borg"));
                Assert.Equal(1, token.Power);
                Assert.Equal(1, token.BaseToughness);
            });
        });
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, false, false, true)]
    public void Activate_TapForEvasion_TargetsOnlyLegalReadyCreatures(bool stack, bool local, bool disabled, bool shroud)
    {
        var source = Read("Jefferies Tube", "Artifact", Evasion, "{1}", local, disabled,
            new
            {
                line = Evasion,
                requires = "artifact",
                when = "activate",
                kind = "cantBeBlocked",
                cost = "{3}",
                tap = true,
                target = "creatureYouControl"
            });
        Run([source, Body("Attacker", 4, 3) with { OracleText = shroud ? "Shroud" : "" }], stack, (_, player) =>
        {
            var device = Deploy(player, 1);
            var target = Deploy(player, 2);
            player.Mana.Float(new Mana(ManaColor.Blue, 3));
            player.Policy.Activate();
            bool expected = !disabled && !shroud;
            Assert.Equal(expected, device.Tapped);
            Assert.Equal(expected, target.TemporaryUnblockable);
            Assert.Equal(expected ? 0 : 3, player.Mana.Available);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HistoricTopSource_OutsideOwnTurn_NoArtifactPermission(bool stack)
    {
        var source = Read("Zefram Cochrane, Warp Pioneer", "Legendary Creature — Human Pilot",
            "You may look at the top card of your library any time.\n" + Top + "\n" + Charge, "{2}{U}", false, false, new { });
        var artifact = new GoldfishCard { Name = "Hull", Types = CardType.Artifact, IsPermanent = true };
        Run([source, .. Enumerable.Repeat(artifact, 12)], stack, (_, player) =>
        {
            var grant = Deploy(player, 1);
            Assert.Same(grant, player.HistoricTopSource(player.TopCard));
            player.EndTurnState();
            Assert.Null(player.HistoricTopSource(player.TopCard));
        });
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    public void Cast_TopArtifact_UsesOnePermissionAndDoesNotMakeFood(bool stack, bool local, bool disabled)
    {
        var source = Read("Zefram Cochrane, Warp Pioneer", "Legendary Creature — Human Pilot",
            "You may look at the top card of your library any time.\n" + Top + "\n" + Charge, "{2}{U}", local, disabled,
            new { line = Top, requires = "creature", when = "continuous", kind = "castFromTop", filter = "artifact", limit = "onceEachOwnTurn" });
        var artifact = new GoldfishCard
        {
            Name = "Hull",
            Types = CardType.Artifact | CardType.Spacecraft,
            IsPermanent = true,
            ManaValue = 2,
            CastingCost = new Cost { Generic = 2 },
        };
        var ordinary = artifact with { Name = "Ordinary artifact", Types = CardType.Artifact };
        Run([source, ordinary, .. Enumerable.Repeat(Blank, 9), artifact, artifact], stack, (_, player) =>
        {
            Deploy(player, 1);
            player.Hand.Clear();
            while (player.TopCard >= 0 && player.Card(player.TopCard).Name != artifact.Name)
            {
                player.RemoveTop();
            }
            Assert.True(player.TopCard >= 0);
            player.Mana.Float(new Mana(ManaColor.Blue, 4));
            player.Policy.CastNext();
            player.Policy.CastNext();
            Assert.Equal(disabled ? 1 : 2, player.Board.Count);
            Assert.Equal(disabled ? 4 : 2, player.Mana.Available);
            Assert.Equal(0, player.TokenCount(GoldfishTokenType.Food));
            if (!disabled)
            {
                Assert.Equal(2, player.Board[1].Charge);
            }
            player.Resolve(2);
            Assert.Equal(0, player.Board[^1].Charge);
        });
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, false, false, true)]
    public void Cast_GraveyardTutor_ReturnsCreatureAndExilesOnResolutionOrCounter(bool stack, bool local, bool disabled, bool counter)
    {
        var source = Read("Federation Resupply", "Sorcery", Search + "\n" + Recast, "{1}{W}", local, disabled,
            new { line = Recast, requires = "sorcery", when = "graveyard", kind = "beamMeUp", cost = "{3}{W}" });
        Assert.NotNull(source.Search);
        var ship = new GoldfishCard { Name = "Cargo", IsPermanent = true, Types = CardType.Artifact | CardType.Spacecraft };
        Run([source, Body("Crew", 2, 2), .. Enumerable.Repeat(Blank, 10), ship], stack, (game, player) =>
        {
            Assert.True(player.Hand.Remove(1));
            player.RecordGraveyardCard(1);
            var crew = Deploy(player, 2);
            player.Mana.Float(new Mana(ManaColor.White, 4));
            if (counter)
            {
                game.Seats[1].Player.Mana.Float(new Mana(ManaColor.Blue, 1));
            }
            player.Policy.Activate();
            Assert.Equal(!disabled, crew.Removed);
            Assert.Equal(!disabled, player.Hand.Contains(2));
            Assert.Equal(disabled ? 4 : 0, player.Mana.Available);
            Assert.Equal(!disabled && !counter, player.Hand.Contains(13));
            Assert.DoesNotContain(1, player.Hand);
            if (!disabled)
            {
                Assert.DoesNotContain(1, player.Graveyard);
            }
        }, counter);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Cast_ReturnCreatureCost_OnlySurvivingEmperorSeesManaSpent(bool stack, bool returnEmperor)
    {
        var spell = Read("Federation Resupply", "Sorcery", Search + "\n" + Recast, "{1}{W}", false, false, new { });
        var crew = Body("Crew", 2, 2) with { ManaValue = returnEmperor ? 5 : 1 };
        Run([spell, GoldfishCounterTransformTests.Emperor, crew], stack, (game, player) =>
        {
            Assert.True(player.Hand.Remove(1));
            player.RecordGraveyardCard(1);
            var emperor = Deploy(player, 2);
            var other = Deploy(player, 3);
            player.Mana.Float(new Mana(ManaColor.White, 4));
            player.Policy.Activate();

            Assert.Equal(returnEmperor, emperor.Removed);
            Assert.Equal(!returnEmperor, other.Removed);
            Assert.Equal(returnEmperor ? 0 : 1, emperor.PowerCounters);
            Assert.DoesNotContain(1, player.Graveyard);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cast_OrdinaryTutor_StaysInGraveyardWithoutFullReturnCost(bool stack)
    {
        var source = Read("Federation Resupply", "Sorcery", Search + "\n" + Recast, "{1}{W}", false, false, new { });
        Run([source, Body("Crew", 2, 2)], stack, (_, player) =>
        {
            var crew = Deploy(player, 2);
            Assert.True(player.Cast(1, free: true));
            player.Mana.Float(new Mana(ManaColor.White, 3));
            player.Policy.Activate();
            Assert.Contains(1, player.Graveyard);
            Assert.False(crew.Removed);
            Assert.Equal(3, player.Mana.Available);
        });
    }

    [Fact]
    public void CombatDamage_NoHitOrNonartifact_DoesNotSpendMana()
    {
        var source = Read("Antagonist Incorporator", "Artifact Creature — Borg", Grant, "{1}{W}", false, false, new { });
        Run([source, Body("Crew", 2, 2)], false, (_, player) =>
        {
            var artifact = Deploy(player, 1);
            var ordinary = Deploy(player, 2);
            player.Mana.Float(new Mana(ManaColor.Blue, 1));
            player.QueueCombatDamage(artifact, 0);
            player.QueueCombatDamage(ordinary, 3);
            player.ResolveTriggers();
            Assert.Equal(1, player.Mana.Available);
            Assert.Equal(2, player.Board.Count);
        });
    }

    [Fact]
    public void Profile_IncompleteOrMispricedInstruction_DoesNotBind()
    {
        var stale = Read("Jefferies Tube", "Artifact", Evasion.Replace("{3}", "{1}"), "{1}", false, false, new { });
        Assert.False(stale.PrintedAbilitiesBound);
        Assert.Throws<InvalidDataException>(() => Read("Jefferies Tube", "Artifact", Evasion, "{1}", true, false,
            new
            {
                line = Evasion,
                requires = "artifact",
                when = "activate",
                kind = "cantBeBlocked",
                cost = "{2}",
                tap = true,
                target = "creatureYouControl"
            }));
    }

    private static GoldfishCard Read(string name, string type, string text, string mana, bool local, bool disabled, object ability)
    {
        if (local)
        {
            name = "New source";
        }
        var rules = local ? LocalRules(JsonSerializer.Serialize(new { card = name, note = "Test", abilities = new[] { ability } }))
            : disabled ? LocalRules(JsonSerializer.Serialize(new { card = name, enabled = false })) : GoldfishCardRules.Default;
        var card = Card(name, type, text, mana, 2) with { Power = "2", Toughness = "3" };
        var (_, library) = GoldfishCardProfiler.ProfileCards([new DeckCardEntry { Card = card, Quantity = 1 }], rules);
        return Assert.Single(library);
    }

    private static GoldfishPlayer.Permanent Deploy(GoldfishPlayer player, int id)
    {
        Assert.True(player.Hand.Remove(id));
        var source = new GoldfishPlayer.Permanent(player.Card(id), id, -1, false, false, player.Card(id).Power);
        player.Board.Add(source);
        return source;
    }

    private static void Run(GoldfishCard[] cards, bool stack, Action<TableGame, GoldfishPlayer> test, bool counter = false)
    {
        StackAnswer[] answers = counter ? [new StackAnswer(1, 1, 1)] : [];
        var pilot = stack ? new GoldfishStackPilot(answers) { UseCardModels = true } : null;
        var game = new TableGame([Deck([Blank], cards), Deck([Blank], [counter ? Interaction("Counter target spell.") : Blank]),
            Deck([Blank], []), Deck([Blank], [])], 7, 0, [0, 1, 2, 3],
            new GoldfishScript { KeepOpeningHand = true, KeepDeckOrder = true }, stackPilot: pilot);
        bool ran = false;
        game.Run(default, seat =>
        {
            if (game.Turn == 1)
            {
                ran = true;
                test(game, seat.Player);
            }
        });
        Assert.True(ran);
    }
}
