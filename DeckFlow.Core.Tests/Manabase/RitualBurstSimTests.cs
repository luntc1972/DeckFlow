using System.Collections.Generic;

using DeckFlow.Core.Manabase;

using Xunit;

namespace DeckFlow.Core.Tests;

public sealed class RitualBurstSimTests
{
    [Fact]
    public void DarkRitual_LiftsTripleBlackSpell()
    {
        SpellRequirement spell = TripleBlackSpell();
        ManabaseDeck deck = BuildDeck(
            blackLands: 10,
            redLands: 23,
            spell,
            new OneShotMana
            {
                Name = "Dark Ritual",
                ProducedColors = new[] { ManaColor.Black },
                ProducedAmount = 3,
                OwnPips = Pip((ManaColor.Black, 1)),
                OwnManaValue = 1,
            });

        CardCastability off = CastabilitySimulator.Simulate(deck, 99, spell, effectiveTurn: 3, genericReduction: 0, ritualBurst: false);
        CardCastability on = CastabilitySimulator.Simulate(deck, 99, spell, effectiveTurn: 3, genericReduction: 0, ritualBurst: true);

        Assert.True(on.CastPercent > off.CastPercent, $"ritual burst should raise castability (off={off.CastPercent}, on={on.CastPercent})");
        Assert.True(on.CastPercent >= off.CastPercent + 5, $"ritual lift should be material (off={off.CastPercent}, on={on.CastPercent})");
    }

    [Fact]
    public void DarkRitual_WithoutBlackSource_DoesNotLift()
    {
        SpellRequirement spell = TripleBlackSpell();
        ManabaseDeck deck = BuildDeck(
            blackLands: 0,
            redLands: 33,
            spell,
            new OneShotMana
            {
                Name = "Dark Ritual",
                ProducedColors = new[] { ManaColor.Black },
                ProducedAmount = 3,
                OwnPips = Pip((ManaColor.Black, 1)),
                OwnManaValue = 1,
            });

        CardCastability off = CastabilitySimulator.Simulate(deck, 99, spell, effectiveTurn: 3, genericReduction: 0, ritualBurst: false);
        CardCastability on = CastabilitySimulator.Simulate(deck, 99, spell, effectiveTurn: 3, genericReduction: 0, ritualBurst: true);

        Assert.Equal(0, off.CastPercent);
        Assert.Equal(off.CastPercent, on.CastPercent);
    }

    [Fact]
    public void RedRitual_DoesNotHelpDoubleBlueSpell()
    {
        SpellRequirement spell = new()
        {
            Name = "Counter Tide",
            ManaValue = 2,
            Pips = Pip((ManaColor.Blue, 2)),
        };
        ManabaseDeck deck = BuildDeck(
            blackLands: 0,
            redLands: 14,
            spell,
            new OneShotMana
            {
                Name = "Rite of Flame",
                ProducedColors = new[] { ManaColor.Red },
                ProducedAmount = 2,
                OwnPips = Pip((ManaColor.Red, 1)),
                OwnManaValue = 1,
            },
            blueLands: 8,
            fillerCount: 76);

        CardCastability off = CastabilitySimulator.Simulate(deck, 99, spell, effectiveTurn: 2, genericReduction: 0, ritualBurst: false);
        CardCastability on = CastabilitySimulator.Simulate(deck, 99, spell, effectiveTurn: 2, genericReduction: 0, ritualBurst: true);

        Assert.Equal(off.CastPercent, on.CastPercent);
    }

    [Fact]
    public void RitualBurstOff_IgnoresDeckOneShotsData()
    {
        SpellRequirement spell = TripleBlackSpell();
        OneShotMana ritual = new()
        {
            Name = "Dark Ritual",
            ProducedColors = new[] { ManaColor.Black },
            ProducedAmount = 3,
            OwnPips = Pip((ManaColor.Black, 1)),
            OwnManaValue = 1,
        };
        ManabaseDeck baseline = BuildDeck(blackLands: 10, redLands: 23, spell, oneShot: null);
        ManabaseDeck withOneShots = BuildDeck(blackLands: 10, redLands: 23, spell, ritual);

        CardCastability clean = CastabilitySimulator.Simulate(baseline, 99, spell, effectiveTurn: 3, genericReduction: 0, ritualBurst: false);
        CardCastability carryingData = CastabilitySimulator.Simulate(withOneShots, 99, spell, effectiveTurn: 3, genericReduction: 0, ritualBurst: false);

        Assert.Equal(clean.RepresentativeOpeners, carryingData.RepresentativeOpeners);
        Assert.Equal(
            clean with { RepresentativeOpeners = System.Array.Empty<OpeningHandSample>() },
            carryingData with { RepresentativeOpeners = System.Array.Empty<OpeningHandSample>() });
    }

    [Fact]
    public void ReserveGenericForRamp_RitualBridgeDelayIsObservable()
    {
        SpellRequirement spell = new()
        {
            Name = "BBBB? No, Just Four",
            ManaValue = 4,
            Pips = Pip((ManaColor.Black, 1)),
        };

        var sources = new List<ManaSource>();
        for (int i = 0; i < 24; i++)
        {
            sources.Add(new ManaSource
            {
                Name = $"Swamp {i}",
                Produces = new[] { ManaColor.Black },
                IsLand = true,
            });
        }

        for (int i = 0; i < 4; i++)
        {
            sources.Add(new ManaSource
            {
                Name = "Charcoal Diamond",
                Produces = new[] { ManaColor.Black },
                IsLand = false,
                Weight = 0.75,
                DeployCost = 2,
            });
        }

        ManabaseDeck deck = new()
        {
            TotalCards = 60,
            CommanderCount = 0,
            AverageManaValue = 2.0,
            Sources = sources,
            Spells = new List<SpellRequirement>
            {
                spell,
                new() { Name = "Charcoal Diamond", ManaValue = 2, Pips = Pip(), IsManaSource = true },
            },
            OneShots = Enumerable.Range(0, 4)
                .Select(_ => new OneShotMana
                {
                    Name = "Dark Ritual",
                    ProducedColors = new[] { ManaColor.Black },
                    ProducedAmount = 3,
                    OwnPips = Pip((ManaColor.Black, 1)),
                    OwnManaValue = 1,
                })
                .ToList(),
            IsSingleton = false,
        };

        CardCastability withoutReserve = CastabilitySimulator.Simulate(
            deck, 60, spell, effectiveTurn: 2, genericReduction: 0, gateRampOnCastable: false, ritualBurst: true);
        CardCastability withReserve = CastabilitySimulator.Simulate(
            deck, 60, spell, effectiveTurn: 2, genericReduction: 0, gateRampOnCastable: true, ritualBurst: true);

        Assert.True(withReserve.CastPercent < withoutReserve.CastPercent,
            $"reserve should lower cast% when same-turn ramp plus ritual would otherwise double-spend mana (off={withoutReserve.CastPercent}, on={withReserve.CastPercent})");
        Assert.True(withReserve.AverageDelay > withoutReserve.AverageDelay,
            $"reserve should delay the payoff when the ritual only bridges the gap after same-turn ramp (off={withoutReserve.AverageDelay}, on={withReserve.AverageDelay})");
    }

    [Theory]
    [InlineData(ManabaseMode.Cedh)]
    [InlineData(ManabaseMode.Focused)]
    public void CompetitiveModes_CreditRitualBurst(ManabaseMode mode)
    {
        SpellRequirement spell = TripleBlackSpell();
        ManabaseDeck deck = BuildDeck(
            blackLands: 10,
            redLands: 23,
            spell,
            new OneShotMana
            {
                Name = "Dark Ritual",
                ProducedColors = new[] { ManaColor.Black },
                ProducedAmount = 3,
                OwnPips = Pip((ManaColor.Black, 1)),
                OwnManaValue = 1,
            });

        ManabaseReport off = ManabaseAnalyzer.Analyze(deck, mode, CommanderImportance.Standard, ritualBurst: false);
        ManabaseReport on = ManabaseAnalyzer.Analyze(deck, mode, CommanderImportance.Standard, ritualBurst: true);

        int offCast = off.Castability.Single(c => c.Name == spell.Name).CastPercent;
        int onCast = on.Castability.Single(c => c.Name == spell.Name).CastPercent;

        Assert.True(onCast > offCast, $"{mode} ritual burst should raise castability (off={offCast}, on={onCast})");
    }

    [Fact]
    public void CasualMode_SuppressesRitualBurst()
    {
        SpellRequirement spell = TripleBlackSpell() with { IsFinisher = true };
        ManabaseDeck deck = BuildDeck(
            blackLands: 10,
            redLands: 23,
            spell,
            ConditionalRitual("Rain of Filth", OneShotManaCondition.SacrificeLands, produced: 1, cost: 1));

        ManabaseReport off = ManabaseAnalyzer.Analyze(deck, ManabaseMode.Casual, CommanderImportance.Standard, ritualBurst: false);
        ManabaseReport on = ManabaseAnalyzer.Analyze(deck, ManabaseMode.Casual, CommanderImportance.Standard, ritualBurst: true);

        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(off), System.Text.Json.JsonSerializer.Serialize(on));
    }

    [Theory]
    [InlineData(0, 1, false)]
    [InlineData(4, 1, true)]
    [InlineData(4, 5, false)]
    public void Culling_RequiresACreatureCheaperThanTheAttemptTurn(int creatures, int creatureManaValue, bool lifts)
    {
        SpellRequirement spell = TripleBlackSpell() with { ManaValue = 4 };
        ManabaseDeck deck = BuildConditionalDeck(spell, 2, 12, creatures, creatureManaValue,
            ConditionalRitual("Culling the Weak", OneShotManaCondition.SacrificeCreature, produced: 4, cost: 1));

        Assert.Equal(lifts, SimulateConditional(deck, spell) > 0);
        Assert.Equal(0, SimulateConditional(deck, spell, burst: false));
    }

    [Fact]
    public void Culling_CanUseADrawnCreatureManaSource()
    {
        SpellRequirement spell = TripleBlackSpell() with { ManaValue = 4 };
        ManabaseDeck deck = BuildConditionalDeck(spell, 2, 12, 1, 1,
            ConditionalRitual("Culling the Weak", OneShotManaCondition.SacrificeCreature, produced: 4, cost: 1));
        SpellRequirement dork = deck.Spells[1] with { IsManaSource = true };
        deck = deck with
        {
            Spells = [spell, dork],
            Sources = [.. deck.Sources, new ManaSource { Name = dork.Name, IsLand = false, Produces = [ManaColor.Black] }],
        };

        Assert.Equal(0, SimulateConditional(deck, spell, burst: false));
        Assert.True(SimulateConditional(deck, spell) > 0);
    }

    [Fact]
    public void Culling_UsesEachEligibleCreatureAtMostOncePerAttempt()
    {
        SpellRequirement spell = TripleBlackSpell() with { ManaValue = 6 };
        OneShotMana culling = ConditionalRitual("Culling the Weak", OneShotManaCondition.SacrificeCreature, produced: 4, cost: 1);
        ManabaseDeck deck = BuildConditionalDeck(spell, 2, 12, 2, 1, culling, culling);
        ManabaseDeck oneCreature = deck with { Spells = deck.Spells.Take(2).ToArray() };

        Assert.Equal(0, SimulateConditional(oneCreature, spell));
        Assert.True(SimulateConditional(deck, spell) > 0);
    }

    [Fact]
    public void Songs_UsesHalfTheEligibleCreatureDraws()
    {
        SpellRequirement spell = TripleBlackSpell() with { ManaValue = 6 };
        OneShotMana songs = ConditionalRitual("Songs of the Damned", OneShotManaCondition.CreatureCardsInGraveyard, produced: 1, cost: 3);
        ManabaseDeck deck = BuildConditionalDeck(spell, 5, 14, 8, 1, songs);

        Assert.Equal(0, SimulateConditional(deck with { Spells = [spell] }, spell));
        Assert.Equal(0, SimulateConditional(deck with { Spells = deck.Spells.Take(8).ToArray() }, spell));
        Assert.Equal(0, SimulateConditional(deck, spell, burst: false));
        Assert.True(SimulateConditional(deck, spell) > 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConditionalRitual_XCostCreatureMatchesFixedCostCreature(bool songs)
    {
        ManabaseDeck ballista = ClassifyConditionalDeck(WalkingBallista, songs);
        ManabaseDeck inert = ClassifyConditionalDeck(InertArtifact, songs);
        ManabaseDeck fixedCost = ClassifyConditionalDeck(FixedCostCreature, songs);

        int ballistaChance = SimulateConditional(ballista, ConditionalTarget(ballista));

        Assert.True(ballistaChance > SimulateConditional(inert, ConditionalTarget(inert)));
        Assert.Equal(SimulateConditional(fixedCost, ConditionalTarget(fixedCost)), ballistaChance);
    }

    [Theory]
    // With the grace turn, cast attempts fall on turns 1 and 2, or turns 2 and 3.
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void Culling_XXCreatureFirstQualifiesOnTurnThree(int turn, bool lifts)
    {
        ManabaseDeck ballista = ClassifyConditionalDeck(WalkingBallista);
        ManabaseDeck inert = ClassifyConditionalDeck(InertArtifact);
        ManabaseDeck fixedCost = ClassifyConditionalDeck(FixedCostCreature);

        int baseline = SimulateConditional(inert, ConditionalTarget(inert), turn: turn);
        int fixedChance = SimulateConditional(fixedCost, ConditionalTarget(fixedCost), turn: turn);
        int ballistaChance = SimulateConditional(ballista, ConditionalTarget(ballista), turn: turn);

        Assert.Equal(lifts, fixedChance > baseline);
        Assert.Equal(fixedChance, ballistaChance);
    }

    [Fact]
    public void Culling_XCostInstantAddsNothing()
    {
        ManabaseDeck instant = ClassifyConditionalDeck(new CardFact
        {
            Name = "Variable Instant",
            Quantity = 8,
            ManaCost = "{X}",
            ManaValue = 0,
            TypeLine = "Instant",
        });
        ManabaseDeck inert = ClassifyConditionalDeck(InertArtifact);

        Assert.Equal(SimulateConditional(inert, ConditionalTarget(inert)),
            SimulateConditional(instant, ConditionalTarget(instant)));
    }

    [Fact]
    public void Analyze_XCostCreatureHasNoCastabilityRow()
    {
        ManabaseDeck deck = ClassifyConditionalDeck(WalkingBallista);

        ManabaseReport report = ManabaseAnalyzer.Analyze(deck, ManabaseMode.Cedh);

        Assert.Contains(report.Castability, row => row.Name == ConditionalTargetName);
        Assert.DoesNotContain(report.Castability, row => row.Name == WalkingBallista.Name);
    }

    [Fact]
    public void Culling_RitualBurstOffIgnoresXCostCreature()
    {
        ManabaseDeck ballista = ClassifyConditionalDeck(WalkingBallista);
        ManabaseDeck inert = ClassifyConditionalDeck(InertArtifact);

        Assert.Equal(SimulateConditional(inert, ConditionalTarget(inert), burst: false),
            SimulateConditional(ballista, ConditionalTarget(ballista), burst: false));
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public void Rain_OnlyHelpsNonCommanderFinishers(bool finisher, bool commander, bool lifts)
    {
        SpellRequirement spell = TripleBlackSpell() with { ManaValue = 5, IsFinisher = finisher, IsCommander = commander };
        ManabaseDeck deck = BuildConditionalDeck(spell, 3, 12, 0, 0,
            ConditionalRitual("Rain of Filth", OneShotManaCondition.SacrificeLands, produced: 1, cost: 1));

        Assert.Equal(lifts, SimulateConditional(deck, spell) > 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rain_PlanPresenceUsesTheTrackedPlanCardsFinisherMark(bool finisher)
    {
        SpellRequirement spell = TripleBlackSpell() with { ManaValue = 5, IsFinisher = finisher, PlanRoles = PlanRole.Payoff };
        OneShotMana rain = ConditionalRitual("Rain of Filth", OneShotManaCondition.SacrificeLands, produced: 1, cost: 1);
        ManabaseDeck deck = BuildConditionalDeck(spell, 3, 12, 0, 0, rain) with
        {
            Spells =
            [
                spell,
                new SpellRequirement
                {
                    Name = rain.Name, ManaValue = 1, Pips = rain.OwnPips, PlanRoles = PlanRole.TutorCombo,
                },
            ],
        };

        ManabasePlanPresence result = CastabilitySimulator.SimulatePlanPresence(deck, deck.TotalCards,
            trials: 1_000, ritualBurst: true);

        Assert.Equal(finisher, result.PayoffPercent > 0);
    }

    private const string ConditionalTargetName = "Conditional Ritual Target";

    private static readonly CardFact WalkingBallista = new()
    {
        Name = "Walking Ballista",
        Quantity = 8,
        ManaCost = "{X}{X}",
        ManaValue = 0,
        TypeLine = "Artifact Creature — Construct",
    };

    private static readonly CardFact InertArtifact = WalkingBallista with
    {
        Name = "Inert Artifact",
        ManaCost = "{2}",
        ManaValue = 2,
        TypeLine = "Artifact",
    };

    private static readonly CardFact FixedCostCreature = WalkingBallista with
    {
        Name = "Fixed-Cost Creature",
        ManaCost = "{2}",
        ManaValue = 2,
    };

    private static ManabaseDeck ClassifyConditionalDeck(CardFact filler, bool songs = false) =>
        ManabaseClassifier.Classify(
        [
            new CardFact
            {
                Name = "Swamp",
                Quantity = songs ? 5 : 2,
                TypeLine = "Basic Land — Swamp",
                ProducedMana = ["B"],
            },
            new CardFact
            {
                Name = ConditionalTargetName,
                Quantity = 1,
                ManaCost = songs ? "{3}{B}{B}{B}" : "{1}{B}{B}{B}",
                ManaValue = songs ? 6 : 4,
                TypeLine = "Sorcery",
            },
            new CardFact
            {
                Name = songs ? "Songs of the Damned" : "Culling the Weak",
                Quantity = 1,
                ManaCost = "{B}",
                ManaValue = 1,
                TypeLine = "Instant",
                ProducedMana = ["B"],
                OracleText = songs
                    ? "Add {B} for each creature card in your graveyard."
                    : "As an additional cost to cast this spell, sacrifice a creature. Add {B}{B}{B}{B}.",
            },
            filler,
        ], isSingleton: false);

    private static SpellRequirement ConditionalTarget(ManabaseDeck deck) =>
        deck.Spells.Single(spell => spell.Name == ConditionalTargetName);

    private static int SimulateConditional(ManabaseDeck deck, SpellRequirement spell, bool burst = true, int? turn = null) =>
        CastabilitySimulator.Simulate(deck, deck.TotalCards, spell, turn ?? spell.ManaValue, genericReduction: 0,
            trials: 1_000, ritualBurst: burst).CastPercent;

    private static OneShotMana ConditionalRitual(string name, OneShotManaCondition condition, int produced, int cost) => new()
    {
        Name = name,
        Condition = condition,
        ProducedColors = [ManaColor.Black],
        ProducedAmount = produced,
        OwnPips = Pip((ManaColor.Black, 1)),
        OwnManaValue = cost,
    };

    private static ManabaseDeck BuildConditionalDeck(SpellRequirement spell, int lands, int librarySize,
        int creatures, int creatureManaValue, params OneShotMana[] rituals)
    {
        ManabaseDeck deck = BuildDeck(lands, 0, spell, oneShot: null, fillerCount: 0);
        return deck with
        {
            TotalCards = librarySize,
            OneShots = rituals,
            Spells = [spell, .. Enumerable.Range(0, creatures).Select(i => new SpellRequirement
            {
                Name = $"Creature {i}",
                Kinds = SpellKinds.Creature,
                ManaValue = creatureManaValue,
                Pips = Pip(),
            })],
        };
    }

    private static SpellRequirement TripleBlackSpell() => new()
    {
        Name = "Necro Burst",
        ManaValue = 3,
        Pips = Pip((ManaColor.Black, 3)),
    };

    private static ManabaseDeck BuildDeck(
        int blackLands,
        int redLands,
        SpellRequirement spell,
        OneShotMana? oneShot,
        int blueLands = 0,
        int fillerCount = 65)
    {
        var sources = new List<ManaSource>();
        for (int i = 0; i < blackLands; i++)
        {
            sources.Add(new ManaSource { Name = $"Swamp {i}", Produces = new[] { ManaColor.Black }, IsLand = true });
        }

        for (int i = 0; i < redLands; i++)
        {
            sources.Add(new ManaSource { Name = $"Mountain {i}", Produces = new[] { ManaColor.Red }, IsLand = true });
        }

        for (int i = 0; i < blueLands; i++)
        {
            sources.Add(new ManaSource { Name = $"Island {i}", Produces = new[] { ManaColor.Blue }, IsLand = true });
        }

        var spells = new List<SpellRequirement> { spell };
        for (int i = 0; i < fillerCount; i++)
        {
            spells.Add(new SpellRequirement
            {
                Name = $"Filler {i}",
                ManaValue = 3,
                Pips = Pip(),
            });
        }

        return new ManabaseDeck
        {
            TotalCards = 99,
            CommanderCount = 0,
            AverageManaValue = 3.0,
            Sources = sources,
            Spells = spells,
            OneShots = oneShot is null ? System.Array.Empty<OneShotMana>() : new[] { oneShot },
        };
    }

    private static IReadOnlyDictionary<ManaColor, int> Pip(params (ManaColor Color, int Count)[] pips)
    {
        var result = new Dictionary<ManaColor, int>();
        foreach ((ManaColor color, int count) in pips)
        {
            result[color] = count;
        }

        return result;
    }
}
