using System.CommandLine;
using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.CLI.Agent;
using DeckFlow.CLI.AgentTools;
using DeckFlow.Core.Agent;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

/// <summary>Checks agent-facing Goldfish reports, assembly estimates, and observation accounting.</summary>
public sealed class AgentGoldfishTests
{
    /// <summary>Verifies that unsupported and partially read cards retain their IDs and copy counts.</summary>
    [Fact]
    public void Goldfish_UnmodeledAndPartialCards_ListedByIdAndCopy()
    {
        Guid partialId = new("00000000-0000-0000-0000-000000000001");
        Guid unmodeledId = new("00000000-0000-0000-0000-000000000002");
        Guid fullId = new("00000000-0000-0000-0000-000000000003");
        AgentGoldfishCoverage coverage = AgentGoldfishCoverage.Build(
            [
                new AgentCardQuantity { CardId = partialId, Quantity = 2 },
                new AgentCardQuantity { CardId = unmodeledId, Quantity = 1 },
                new AgentCardQuantity { CardId = fullId, Quantity = 1 }
            ],
            [
                AgentGoldfishEffectParser.Parse(new AgentCardFacts
                {
                    CardId = partialId,
                    Name = "Draw and discard",
                    TypeLine = "Sorcery",
                    OracleText = "Draw two cards, then discard a card."
                }),
                AgentGoldfishEffectParser.Parse(new AgentCardFacts
                {
                    CardId = fullId,
                    Name = "Forest",
                    TypeLine = "Basic Land — Forest",
                    OracleText = "({T}: Add {G}.)"
                })
            ]);

        Assert.Collection(coverage.PartiallyModeled,
            copy => Assert.Equal(new AgentGoldfishCardCopy(partialId, 0), copy),
            copy => Assert.Equal(new AgentGoldfishCardCopy(partialId, 1), copy));
        Assert.Equal(new AgentGoldfishCardCopy(unmodeledId, 0), Assert.Single(coverage.Unmodeled));
    }

    /// <summary>Verifies that unread Oracle text keeps an otherwise modeled card in partial coverage.</summary>
    [Fact]
    public void Goldfish_ResidualOracleText_PartiallyModeledListed()
    {
        AgentGoldfishParseResult parsed = AgentGoldfishEffectParser.Parse(new AgentCardFacts
        {
            CardId = Guid.Empty,
            Name = "Draw and discard",
            TypeLine = "Sorcery",
            OracleText = "Draw two cards, then discard a card."
        });

        Assert.Equal(AgentGoldfishModelingStatus.PartiallyModeled, parsed.Status);
        AgentGoldfishDraw draw = Assert.IsType<AgentGoldfishDraw>(Assert.Single(parsed.Effects));
        Assert.Equal(2, draw.Count);
        Assert.Equal(AgentGoldfishEffectSource.CardFacts, draw.Source);
    }

    /// <summary>Verifies that ambiguous text is excluded from modeled effects.</summary>
    [Fact]
    public void Goldfish_AmbiguousEffect_NotModeled()
    {
        string[] oracleTexts =
        [
            "Add X mana of any one color.",
            "If you control an artifact, draw two cards.",
            "Draw a card. Add X mana of any one color.",
            "Draw a card. {1}, {T}: Add {U}."
        ];
        foreach (string oracleText in oracleTexts)
        {
            AgentGoldfishParseResult parsed = AgentGoldfishEffectParser.Parse(new AgentCardFacts
            {
                CardId = Guid.Empty,
                Name = "Ambiguous spell",
                TypeLine = "Instant",
                ManaCost = "{1}{U}",
                OracleText = oracleText
            });

            Assert.Equal(AgentGoldfishModelingStatus.Unmodeled, parsed.Status);
            Assert.Empty(parsed.Effects);
        }
    }

    /// <summary>Verifies the method label on the reported descriptive interval.</summary>
    [Fact]
    public void Goldfish_DescriptiveIntervals_NamedMethod()
    {
        const double tolerance = 1e-6;
        const double expectedLower = 0.10778928748621183;
        const double expectedUpper = 0.6032267800204347;
        AgentGoldfishInterval wilson = AgentGoldfishInterval.WilsonScore95(3, 10);
        AgentGoldfishInterval normal = AgentGoldfishInterval.NormalApproximation95([1, 3]);

        Assert.Equal("wilson-score-95", wilson.Method);
        Assert.InRange(wilson.Lower!.Value, expectedLower - tolerance, expectedLower + tolerance);
        Assert.InRange(wilson.Upper!.Value, expectedUpper - tolerance, expectedUpper + tolerance);
        Assert.Equal("normal-approximation-95", normal.Method);
        Assert.InRange(normal.Lower!.Value, 0.04 - tolerance, 0.04 + tolerance);
        Assert.InRange(normal.Upper!.Value, 3.96 - tolerance, 3.96 + tolerance);
    }

    /// <summary>Verifies that zero variance produces no normal interval.</summary>
    [Fact]
    public void Goldfish_ZeroVariance_NoNormalInterval()
    {
        AgentGoldfishInterval interval = AgentGoldfishInterval.NormalApproximation95([4, 4, 4]);

        Assert.Equal("normal-approximation-95", interval.Method);
        Assert.Null(interval.Lower);
        Assert.Null(interval.Upper);
        Assert.Equal("no interval (no observed variation)", interval.Note);
    }

    #region Engine and observation tests

    /// <summary>Verifies that identical seeds reproduce the simulation result.</summary>
    [Fact]
    public void Goldfish_SameSeed_Deterministic()
    {
        AgentGoldfishDeckCard island = Land(1, "{U}", quantity: 40);
        AgentGoldfishDeckCard piece = Card(2, "{2}{U}");
        AgentGoldfishDeckCard draw = Card(3, "{U}", "Sorcery", "Draw two cards.", quantity: 5);
        AgentGoldfishDeckCard tutor = HandTutor(4, "{U}");
        AgentGoldfishDeckCard[] deck = [island, piece, draw, tutor];
        AgentRequiredPackage package = Package(piece);
        var settings = new AgentGoldfishSettings(package.Id, 32, 4, 428);

        AgentGoldfishResult first = AgentGoldfishSimulator.Simulate(deck, [], package, settings, "version");
        AgentGoldfishResult repeated = AgentGoldfishSimulator.Simulate(deck, [], package, settings, "version");
        AgentGoldfishResult reseeded = AgentGoldfishSimulator.Simulate(deck, [], package,
            settings with { SeedBlock = 429 }, "version");

        Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(repeated));
        Assert.NotEqual(first.InputFingerprint, reseeded.InputFingerprint);
        Assert.False(first.MeanManaByTurn.SequenceEqual(reseeded.MeanManaByTurn)
            && first.CastableByTurn.SequenceEqual(reseeded.CastableByTurn));
    }

    /// <summary>Verifies that a tutor can find a missing piece and advance package assembly.</summary>
    [Fact]
    public void Goldfish_TutorFindsMissingPiece_EarlierAssembly()
    {
        AgentGoldfishDeckCard land = Land(1, "{U}");
        AgentGoldfishDeckCard tutor = HandTutor(2, "{U}");
        AgentGoldfishDeckCard piece = Card(3, "{4}");
        AgentGoldfishDeckCard top = Card(4, "{3}");
        AgentRequiredPackage package = Package(piece);
        var setup = new AgentGoldfishSimulator.TrialSetup([Copy(top), Copy(piece)], [Copy(tutor)], [Copy(land)]);

        var withTutor = AgentGoldfishSimulator.RunTrial([land, tutor, piece, top], [], package, 2, setup);
        var withoutTutor = AgentGoldfishSimulator.RunTrial(
            [land, tutor with { NeverCast = true }, piece, top], [], package, 2, setup);

        Assert.Equal(1, withTutor.FirstAssembledTurn);
        Assert.Equal(2, withoutTutor.FirstAssembledTurn);
    }

    /// <summary>Verifies that a positive-net ritual can enable an earlier cast.</summary>
    [Fact]
    public void Goldfish_RitualNetMana_EnablesEarlierCast()
    {
        AgentGoldfishDeckCard swamp = Land(1, "{B}", quantity: 3);
        AgentGoldfishDeckCard ritual = Card(2, "{B}", "Instant", "Add {B}{B}{B}.");
        AgentGoldfishDeckCard piece = Card(3, "{B}{B}{B}");
        AgentGoldfishDeckCard top = Card(4, "{6}");
        AgentRequiredPackage package = Package(piece);
        var setup = new AgentGoldfishSimulator.TrialSetup(
            [Copy(top), Copy(swamp, 2)], [Copy(ritual), Copy(piece)], [Copy(swamp), Copy(swamp, 1)]);

        var withRitual = AgentGoldfishSimulator.RunTrial([swamp, ritual, piece, top], [], package, 2, setup);
        var withoutRitual = AgentGoldfishSimulator.RunTrial(
            [swamp, ritual with { NeverCast = true }, piece, top], [], package, 2, setup);

        Assert.True(withRitual.Turns[0].Castable);
        Assert.Equal(2, withRitual.Turns[0].ManaAvailable);
        Assert.Equal(1, withRitual.Turns[0].ManaRemaining);
        Assert.False(withoutRitual.Turns[0].Castable);
        Assert.True(withoutRitual.Turns[1].Castable);
    }

    private const string CullingTheWeakOracleText =
        "As an additional cost to cast this spell, sacrifice a creature. Add {B}{B}{B}{B}.";

    /// <summary>Verifies that a conditional ritual stays unmodeled when no corresponding effect is read.</summary>
    [Theory]
    [InlineData("{2}{B}", "Add {B} for each creature card in your graveyard.")]
    [InlineData("{B}", "Until end of turn, lands you control gain \"Sacrifice this land: Add {B}.\"")]
    [InlineData("{B}", CullingTheWeakOracleText)]
    [InlineData("{R}", "As an additional cost to cast this spell, discard a card.\nAdd {R}{R}{R}.")]
    [InlineData("{R}", "You lose 1 life.\nAs an additional cost to cast this spell, discard a card.\nAdd {R}{R}{R}.")]
    public void Goldfish_ConditionalRitual_ReportedUnmodeledWithoutRitualEffect(string cost, string oracleText)
    {
        AgentGoldfishDeckCard swamp = Land(1, "{B}");
        AgentGoldfishDeckCard ritual = Card(2, cost, "Instant", oracleText);
        AgentGoldfishDeckCard piece = Card(3, "{B}");
        AgentRequiredPackage package = Package(piece);
        var settings = new AgentGoldfishSettings(package.Id, 2, 1, 7);

        AgentGoldfishResult result = AgentGoldfishSimulator.Simulate([swamp, ritual, piece], [], package, settings, "fixture");
        AgentGoldfishCardCopy copy = Copy(ritual);

        Assert.Contains(copy, result.Unmodeled);
        Assert.DoesNotContain(copy, result.PartiallyModeled);
        Assert.DoesNotContain(result.CardEffects,
            entry => entry.Card == copy && entry.Effects.Any(effect => effect is AgentGoldfishRitual));
    }

    /// <summary>Verifies that optional or quoted cost wording does not suppress a supported ritual.</summary>
    [Theory]
    [InlineData("As an additional cost to cast this spell, you may sacrifice a creature.\nAdd {B}{B}{B}.")]
    [InlineData("The phrase \"as an additional cost to cast this spell,\" is reminder text.\nAdd {B}{B}{B}.")]
    public void Goldfish_OptionalOrQuotedAdditionalCost_KeepsRitualEffect(string oracleText)
    {
        AgentGoldfishDeckCard swamp = Land(1, "{B}");
        AgentGoldfishDeckCard ritual = Card(2, "{B}", "Instant", oracleText);
        AgentGoldfishDeckCard piece = Card(3, "{B}");
        AgentRequiredPackage package = Package(piece);
        var settings = new AgentGoldfishSettings(package.Id, 2, 1, 7);

        AgentGoldfishResult result = AgentGoldfishSimulator.Simulate([swamp, ritual, piece], [], package, settings, "fixture");
        AgentGoldfishCardCopy copy = Copy(ritual);

        Assert.Contains(result.CardEffects,
            entry => entry.Card == copy && entry.Effects.Any(effect => effect is AgentGoldfishRitual));
    }

    /// <summary>Verifies that Culling the Weak cannot accelerate a cast without a creature to sacrifice.</summary>
    [Fact]
    public void Goldfish_CullingTheWeak_WithoutCreatureDoesNotEnableTurnTwoCast()
    {
        AgentGoldfishDeckCard swamp = Land(1, "{B}", quantity: 2);
        AgentGoldfishDeckCard ritual = Card(2, "{B}", "Instant", CullingTheWeakOracleText);
        AgentGoldfishDeckCard piece = Card(3, "{3}{B}{B}");
        AgentRequiredPackage package = Package(piece);
        var setup = new AgentGoldfishSimulator.TrialSetup(
            [Copy(swamp), Copy(swamp, 1)], [Copy(ritual), Copy(piece)], []);

        var trial = AgentGoldfishSimulator.RunTrial([swamp, ritual, piece], [], package, 2, setup);

        Assert.False(trial.Turns[1].Castable);
    }

    /// <summary>Verifies that mana-source reporting uses the shared castability classification.</summary>
    [Fact]
    public void Goldfish_ManabaseSources_ReuseCastabilityClassification()
    {
        const string commanderMana = "{T}: Add one mana of any color in your commander's color identity.";
        AgentGoldfishDeckCard tower = Named(Card(1, null, "Land", commanderMana), "Command Tower");
        AgentGoldfishDeckCard signet = Named(Card(2, "{2}", "Artifact", commanderMana), "Arcane Signet");
        AgentGoldfishDeckCard ring = Named(Card(3, "{1}", "Artifact", "{T}: Add {C}{C}."), "Sol Ring");
        AgentGoldfishDeckCard grave = Named(Card(4, null, "Land — Island Swamp",
            "({T}: Add {U} or {B}.)\nAs Watery Grave enters, you may pay 2 life. If you don't, it enters tapped."),
            "Watery Grave");
        AgentGoldfishDeckCard fetch = Named(Card(5, null, "Land",
            "{T}, Pay 1 life, Sacrifice Polluted Delta: Search your library for an Island or Swamp card, put it onto the battlefield, then shuffle."),
            "Polluted Delta");
        AgentGoldfishDeckCard commander = Card(6, "{U}{B}", "Legendary Creature");
        commander = commander with { Facts = commander.Facts! with { ColorIdentity = ["U", "B"] } };
        AgentGoldfishDeckCard bluePiece = Card(7, "{U}", "Instant");
        AgentGoldfishDeckCard colorlessPiece = Card(8, "{C}{C}", "Instant");
        AgentGoldfishDeckCard[] deck = [tower, signet, ring, grave, fetch, commander, bluePiece, colorlessPiece];

        foreach (var (source, amount, isLand) in new[]
        {
            (tower, 1, true), (signet, 1, false), (ring, 2, false), (grave, 1, true), (fetch, 1, true)
        })
        {
            AgentGoldfishDeckCard piece = source == ring ? colorlessPiece : bluePiece;
            var setup = new AgentGoldfishSimulator.TrialSetup([], isLand ? [Copy(source), Copy(piece)] : [Copy(piece)],
                isLand ? [] : [Copy(source)]);
            var turn = AgentGoldfishSimulator.RunTrial(deck, [commander.CardId], Package(piece), 1, setup).Turns[0];

            Assert.Equal(amount, turn.ManaAvailable);
            Assert.True(turn.Castable);
        }

        AgentRequiredPackage package = Package(bluePiece);
        var settings = new AgentGoldfishSettings(package.Id, 2, 1, 7);
        AgentGoldfishResult result = AgentGoldfishSimulator.Simulate(deck, [commander.CardId], package, settings, "version");
        AgentGoldfishResult evidence = JsonSerializer.Deserialize<AgentGoldfishResult>(JsonSerializer.Serialize(result))!;

        foreach (AgentGoldfishDeckCard source in new[] { tower, signet, ring, grave, fetch })
        {
            Assert.DoesNotContain(Copy(source), evidence.Unmodeled);
            AgentGoldfishCardEffects record = Assert.Single(evidence.CardEffects, entry => entry.Card == Copy(source));
            var effect = Assert.IsType<AgentGoldfishManaProducer>(Assert.Single(record.Effects));
            Assert.Equal(AgentGoldfishEffectSource.CardFacts, effect.Source);
        }

        // Find the fixture's named card in the reported classification.
        static AgentGoldfishDeckCard Named(AgentGoldfishDeckCard card, string name) =>
            card with { Facts = card.Facts! with { Name = name } };
    }

    /// <summary>Verifies that generic payment retains sources needed for colored costs when possible.</summary>
    [Fact]
    public void Goldfish_GenericCost_PreservesColoredSources()
    {
        AgentGoldfishDeckCard island = Land(1, "{U}");
        AgentGoldfishDeckCard wastes = Land(2, "{C}");
        AgentGoldfishDeckCard draw = Card(3, "{1}", "Sorcery", "Draw a card.");
        AgentGoldfishDeckCard piece = Card(4, "{U}") with { NeverCast = true };
        var setup = new AgentGoldfishSimulator.TrialSetup(
            [], [Copy(draw), Copy(piece)], [Copy(island), Copy(wastes)]);

        var turn = AgentGoldfishSimulator.RunTrial(
            [island, wastes, draw, piece], [], Package(piece), 1, setup).Turns[0];

        Assert.Equal(1, turn.ManaRemaining);
        Assert.True(turn.Castable);
    }

    /// <summary>Verifies that an instant package piece remains available for assembly.</summary>
    [Fact]
    public void Goldfish_InstantPackagePiece_HeldForAssembly()
    {
        AgentGoldfishDeckCard island = Land(1, "{U}");
        AgentGoldfishDeckCard instant = Card(2, "{U}", "Instant", "Draw a card.");
        var setup = new AgentGoldfishSimulator.TrialSetup([], [Copy(instant)], [Copy(island)]);

        var trial = AgentGoldfishSimulator.RunTrial([island, instant], [], Package(instant), 2, setup);

        Assert.Equal(1, trial.FirstAssembledTurn);
        Assert.All(trial.Turns, turn =>
        {
            Assert.True(turn.Assembled);
            Assert.True(turn.Castable);
            Assert.Equal(1, turn.ManaRemaining);
        });
    }

    /// <summary>Verifies that a card with a never-cast intent stays uncast.</summary>
    [Fact]
    public void Goldfish_NeverCastIntent_NotCast()
    {
        AgentGoldfishDeckCard land = Land(1, "{C}");
        AgentGoldfishDeckCard rock = Card(2, "{1}", "Artifact", "{T}: Add {U}{U}.");
        AgentGoldfishDeckCard piece = Card(3, "{U}{U}");
        AgentRequiredPackage package = Package(piece);
        var setup = new AgentGoldfishSimulator.TrialSetup([], [Copy(rock), Copy(piece)], [Copy(land)]);

        var allowed = AgentGoldfishSimulator.RunTrial([land, rock, piece], [], package, 1, setup).Turns[0];
        var never = AgentGoldfishSimulator.RunTrial(
            [land, rock with { NeverCast = true }, piece], [], package, 1, setup).Turns[0];

        Assert.True(allowed.Castable);
        Assert.True(never.Assembled);
        Assert.False(never.Castable);
        Assert.Equal(1, never.ManaRemaining);
    }

    /// <summary>Verifies that spell slots keep their real identities and mana behavior.</summary>
    [Fact]
    public void Goldfish_SpellsKeepFullIdentity_NotManaInertFiller()
    {
        AgentGoldfishDeckCard land = Land(1, "{C}", quantity: 2);
        AgentGoldfishDeckCard ordinary = Card(2, "{1}", quantity: 2);
        AgentGoldfishDeckCard piece = Card(3, "{U}");
        var setup = new AgentGoldfishSimulator.TrialSetup(
            [], [Copy(piece), Copy(ordinary), Copy(ordinary, 1)], [Copy(land), Copy(land, 1)]);

        var turn = AgentGoldfishSimulator.RunTrial([land, ordinary, piece], [], Package(piece), 1, setup).Turns[0];

        Assert.True(turn.Assembled);
        Assert.False(turn.Castable);
        Assert.Equal(2, turn.ManaAvailable);
        Assert.Equal(0, turn.ManaRemaining);
    }

    /// <summary>Verifies that the report identifies the modeled mulligan and bottoming behavior.</summary>
    [Fact]
    public void Goldfish_Mulligan_DocumentedBottomingModel()
    {
        AgentGoldfishDeckCard land = Land(1, "{U}", quantity: 2);
        AgentGoldfishDeckCard tutor = HandTutor(2, "{U}");
        AgentGoldfishDeckCard piece = Card(3, "{9}");
        AgentGoldfishDeckCard ordinary = Card(4, "{2}", quantity: 4);
        var setup = new AgentGoldfishSimulator.TrialSetup([Copy(ordinary, 3)],
            [Copy(land), Copy(land, 1), Copy(tutor), Copy(piece), Copy(ordinary), Copy(ordinary, 1), Copy(ordinary, 2)],
            [], KeptHandSize: 6);

        var withTutor = AgentGoldfishSimulator.RunTrial([land, tutor, piece, ordinary], [], Package(piece), 2, setup);
        var withoutTutor = AgentGoldfishSimulator.RunTrial(
            [land, tutor with { NeverCast = true }, piece, ordinary], [], Package(piece), 2, setup);

        Assert.True(withTutor.Mulliganed);
        Assert.Equal(1, withTutor.FirstAssembledTurn);
        Assert.False(withoutTutor.Turns[0].Assembled);
        Assert.Equal(2, withoutTutor.FirstAssembledTurn);
    }

    /// <summary>Verifies that games missing assembly contribute a separate share rather than a turn estimate.</summary>
    [Fact]
    public void Goldfish_NotAssembledShare_ReportedSeparatelyNeverAveraged()
    {
        AgentGoldfishDeckCard land = Land(1, "{C}");
        AgentGoldfishDeckCard piece = Card(2, "{U}");
        AgentRequiredPackage package = Package(piece);
        var settings = new AgentGoldfishSettings(package.Id, 2, 2, 0);

        AgentGoldfishResult held = AgentGoldfishSimulator.Simulate([land, piece], [], package, settings, "held");
        AgentGoldfishResult missing = AgentGoldfishSimulator.Simulate([land], [], package, settings, "missing");

        Assert.Equal(1.0, held.AssembledNeverCastable.Proportion);
        Assert.Equal(0.0, held.NotAssembled.Proportion);
        Assert.Equal(0.0, missing.AssembledNeverCastable.Proportion);
        Assert.Equal(1.0, missing.NotAssembled.Proportion);
        Assert.All(held.CastableByTurn.Concat(missing.CastableByTurn), turn => Assert.Equal(0.0, turn.Proportion));
        Assert.DoesNotContain(typeof(AgentGoldfishResult).GetProperties(),
            property => property.Name.Contains("MeanTurn", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Verifies that outcome shares cover the full sample and the report carries its settings.</summary>
    [Fact]
    public void Goldfish_Output_SharesSumToOneAndSettingsOnResult()
    {
        AgentGoldfishDeckCard land = Land(1, "{C}");
        AgentGoldfishDeckCard piece = Card(2, "{0}");
        AgentRequiredPackage package = Package(piece);
        var settings = new AgentGoldfishSettings(package.Id, 4, 3, 77);

        AgentGoldfishResult result = AgentGoldfishSimulator.Simulate([land, piece], [], package, settings, "fixture");

        Assert.Equal("fixture", result.VersionLabel);
        Assert.Equal(settings.PackageId, result.PackageId);
        Assert.Equal(settings.TrialCount, result.TrialCount);
        Assert.Equal(settings.MaximumTurn, result.MaximumTurn);
        Assert.Equal(settings.SeedBlock, result.SeedBlock);
        Assert.Equal("deckflow-goldfish/1", result.SimulatorVersion);
        Assert.Equal("draw-on-turn-1", result.PlayDraw);
        Assert.Matches("^[0-9A-Fa-f]{64}$", result.InputFingerprint);
        Assert.Equal(1.0, result.AssembledAndCastable.Proportion
            + result.AssembledNeverCastable.Proportion + result.NotAssembled.Proportion);
        Assert.Equal(1.0, result.AssembledAndCastable.Proportion);
        Assert.Equal(1.0, result.MulliganRate.Proportion);
        Assert.Equal(1.0, result.LandScrewRate.Proportion);
        Assert.Equal(0.0, result.LandFloodRate.Proportion);
        AgentGoldfishProportion[] shares = [result.AssembledAndCastable, result.AssembledNeverCastable,
            result.NotAssembled, result.MulliganRate, result.LandScrewRate, result.LandFloodRate];
        Assert.All(shares, share => Assert.Equal("wilson-score-95", share.Interval.Method));
        Assert.Equal(new[] { 1, 2, 3 }, result.CastableByTurn.Select(turn => turn.Turn));
        Assert.All(result.CastableByTurn, turn => Assert.Equal("wilson-score-95", turn.Interval.Method));
        Assert.Equal(new[] { 1, 2, 3 }, result.MeanManaByTurn.Select(turn => turn.Turn));
        Assert.All(result.MeanManaByTurn, turn =>
        {
            Assert.Equal(1.0, turn.Mean);
            Assert.Equal("no interval (no observed variation)", turn.Interval.Note);
        });
    }

    /// <summary>Verifies that a Goldfish observation does not claim a comparison winner or significance verdict.</summary>
    [Fact]
    public void Goldfish_Output_NoWinnerOrSignificanceVerdict()
    {
        string[] forbidden = ["difference", "ratio", "rank", "winner", "better", "significance", "pvalue",
            "comparison", "delta", "verdict"];
        AgentGoldfishDeckCard piece = Card(1, "{0}");
        AgentRequiredPackage package = Package(piece);
        AgentGoldfishResult result = AgentGoldfishSimulator.Simulate(
            [piece], [], package, new AgentGoldfishSettings(package.Id, 2, 1, 0), "fixture");

        // Reject property names that imply a comparative verdict.
        void CheckName(string name) => Assert.DoesNotContain(forbidden,
            term => name.Contains(term, StringComparison.OrdinalIgnoreCase));

        // Check all names emitted by the reflected report shape.
        void CheckProperties(Type type)
        {
            if (type.IsGenericType)
            {
                foreach (Type argument in type.GetGenericArguments())
                {
                    CheckProperties(argument);
                }

                return;
            }

            if (type.Namespace != typeof(AgentGoldfishResult).Namespace)
            {
                return;
            }

            foreach (var property in type.GetProperties())
            {
                CheckName(property.Name);
                CheckProperties(property.PropertyType);
            }
        }

        // Walk serialized report fields and check their names for prohibited verdicts.
        void CheckJson(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    CheckName(property.Name);
                    CheckJson(property.Value);
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in element.EnumerateArray())
                {
                    CheckJson(item);
                }
            }
        }

        CheckProperties(typeof(AgentGoldfishResult));
        using JsonDocument json = JsonDocument.Parse(JsonSerializer.Serialize(result));
        CheckJson(json.RootElement);
    }

    /// <summary>Verifies that a commander piece must meet its colored threshold to count as castable.</summary>
    [Fact]
    public void Goldfish_CommanderPieceColoredThreshold_AssemblyAndCastability()
    {
        AgentGoldfishDeckCard blue = Land(1, "{U}", quantity: 2);
        AgentGoldfishDeckCard colorless = Land(2, "{C}", quantity: 3);
        AgentGoldfishDeckCard commander = Card(3, "{U}{U}", "Legendary Creature");
        AgentGoldfishDeckCard piece = Card(4, "{2}");
        AgentGoldfishDeckCard[] deck = [blue, colorless, commander, piece];
        AgentRequiredPackage package = Package(commander, piece);
        package = package with
        {
            Cards = [package.Cards[0] with { Zone = AgentZone.CommandZone }, package.Cards[1]]
        };
        var shortSetup = new AgentGoldfishSimulator.TrialSetup([], [Copy(piece)],
            [Copy(blue), Copy(colorless), Copy(colorless, 1), Copy(colorless, 2)]);
        var enoughSetup = shortSetup with
        {
            Battlefield = [Copy(blue), Copy(blue, 1), Copy(colorless), Copy(colorless, 1)]
        };
        var alreadyCastSetup = shortSetup with
        {
            Battlefield = [Copy(commander), Copy(colorless), Copy(colorless, 1)],
            CommanderCasts = new Dictionary<Guid, int> { [commander.CardId] = 1 }
        };

        var shortResult = AgentGoldfishSimulator.RunTrial(deck, [commander.CardId], package, 1, shortSetup);
        var enoughResult = AgentGoldfishSimulator.RunTrial(deck, [commander.CardId], package, 1, enoughSetup);
        var alreadyCast = AgentGoldfishSimulator.RunTrial(deck, [commander.CardId], package, 1, alreadyCastSetup);
        var taxed = AgentGoldfishSimulator.RunTrial(deck, [commander.CardId], package, 1,
            enoughSetup with { CommanderCasts = alreadyCastSetup.CommanderCasts });

        Assert.Equal(4, shortResult.Turns[0].ManaAvailable);
        Assert.False(shortResult.Turns[0].Assembled);
        Assert.False(shortResult.Turns[0].Castable);
        Assert.Null(shortResult.FirstAssembledTurn);
        Assert.Equal(4, enoughResult.Turns[0].ManaAvailable);
        Assert.Equal(1, enoughResult.FirstAssembledTurn);
        Assert.True(enoughResult.Turns[0].Assembled);
        Assert.True(enoughResult.Turns[0].Castable);
        Assert.Equal(2, alreadyCast.Turns[0].ManaAvailable);
        Assert.True(alreadyCast.Turns[0].Castable);
        Assert.False(taxed.Turns[0].Assembled);
        Assert.False(taxed.Turns[0].Castable);
    }

    /// <summary>Verifies that same-turn assembly uses the colored mana still available after prior casts.</summary>
    [Fact]
    public void Goldfish_SameTurnCasts_RemainingColoredManaPricesPiece()
    {
        AgentGoldfishDeckCard blue = Land(1, "{U}", quantity: 6);
        AgentGoldfishDeckCard first = Card(2, "{U}{U}");
        AgentGoldfishDeckCard draw = Card(3, "{U}{U}", "Sorcery", "Draw a card.");
        AgentGoldfishDeckCard last = Card(4, "{U}{U}");
        AgentGoldfishDeckCard[] deck = [blue, first, draw, last];
        AgentRequiredPackage package = Package(first, last);
        AgentGoldfishCardCopy[] lands = Enumerable.Range(0, 6).Select(copy => Copy(blue, copy)).ToArray();
        var setup = new AgentGoldfishSimulator.TrialSetup([], [Copy(first), Copy(last), Copy(draw)], lands[..4]);

        var four = AgentGoldfishSimulator.RunTrial(deck, [], package, 1, setup).Turns[0];
        var six = AgentGoldfishSimulator.RunTrial(deck, [], package, 1, setup with { Battlefield = lands }).Turns[0];

        Assert.Equal(4, four.ManaAvailable);
        Assert.Equal(0, four.ManaRemaining);
        Assert.True(four.Assembled);
        Assert.False(four.Castable);
        Assert.Equal(6, six.ManaAvailable);
        Assert.True(six.Castable);
    }

    /// <summary>Verifies that a tutored permanent counts toward assembly on the turn it enters.</summary>
    [Fact]
    public void Goldfish_TutorToBattlefield_AssemblyRecordedThatTurn()
    {
        AgentGoldfishDeckCard land = Land(1, "{U}");
        AgentGoldfishDeckCard tutor = Card(2, "{U}", "Sorcery",
            "Search your library for an artifact card, put it onto the battlefield, then shuffle.");
        AgentGoldfishDeckCard first = Card(3, "{3}");
        AgentGoldfishDeckCard target = Card(4, "{9}");
        AgentGoldfishDeckCard top = Card(5, "{5}", "Creature");
        var setup = new AgentGoldfishSimulator.TrialSetup([Copy(top), Copy(target)], [Copy(tutor)],
            [Copy(land), Copy(first)]);

        var result = AgentGoldfishSimulator.RunTrial(
            [land, tutor, first, target, top], [], Package(first, target), 1, setup);

        Assert.Equal(1, result.FirstAssembledTurn);
        Assert.True(result.Turns[0].Assembled);
        Assert.True(result.Turns[0].Castable);
        Assert.Equal(1, result.Turns[0].ManaAvailable);
        Assert.Equal(0, result.Turns[0].ManaRemaining);
    }

    /// <summary>Verifies that sealed settings cannot be changed by the observation call.</summary>
    [Fact]
    public async Task Goldfish_SealedSettings_FixedBeforeCallUnchangeable()
    {
        using var run = new GoldfishFixture();
        await run.InitAsync(GoldfishParameters(trials: "3", maxTurn: "4"), seed: 17);
        var statePath = Path.Combine(run.Root, "agent-runs", run.RunId, "state.json");
        var original = File.ReadAllBytes(statePath);
        var tampered = JsonNode.Parse(original)!;
        tampered["payload"]!["runSpec"]!["toolSettings"]!["parameters"]![AgentGoldfishSettings.TrialsParameter] = "9";
        try
        {
            File.WriteAllText(statePath, tampered.ToJsonString());
            var (code, output) = await run.ObserveAsync();
            Assert.Equal(AgentCommandExitCodes.Rejected, code);
            Assert.Equal(nameof(AgentErrorCode.StateCorrupt), output.GetProperty("error").GetProperty("code").GetString());
            Assert.Equal(0, run.ProviderCalls);
            Assert.Equal(tampered.ToJsonString(), File.ReadAllText(statePath));
        }
        finally
        {
            File.WriteAllBytes(statePath, original);
        }

        AssertGoldfishUncharged(run);
        foreach (var args in new[] { new[] { "--role", "ramp" }, new[] { "--against", run.RevisionId.ToString("D") } })
        {
            var (code, output) = await run.ObserveAsync(args);
            Assert.Equal(AgentCommandExitCodes.Rejected, code);
            Assert.Equal(nameof(AgentErrorCode.InvalidRunInput), output.GetProperty("error").GetProperty("code").GetString());
            AssertGoldfishUncharged(run);
        }

        var (overrideCode, _) = await run.ObserveAsync("--trials", "9");
        Assert.Equal(AgentCommandExitCodes.MalformedInput, overrideCode);
        AssertGoldfishUncharged(run);

        var sealedSettings = run.State.RunSpec.ToolSettings;
        var result = Assert.IsType<AgentGoldfishResult>((await run.ObserveSuccessfullyAsync()).Result);
        Assert.Equal(sealedSettings.Parameters[AgentGoldfishSettings.PackageParameter], result.PackageId);
        Assert.Equal(sealedSettings.Parameters[AgentGoldfishSettings.TrialsParameter], result.TrialCount.ToString());
        Assert.Equal(sealedSettings.Parameters[AgentGoldfishSettings.MaxTurnParameter], result.MaximumTurn.ToString());
        Assert.Equal(sealedSettings.Seed!.Value, result.SeedBlock);
    }

    /// <summary>Verifies that both allowed endpoint settings pass validation.</summary>
    [Fact]
    public async Task Goldfish_SettingsBounds_InclusiveLimits()
    {
        foreach (var (trials, maxTurn) in new[] { ("2", "20"), ("20000", "1") })
        {
            using var run = new GoldfishFixture();
            await run.InitAsync(GoldfishParameters(trials, maxTurn));
            var result = Assert.IsType<AgentGoldfishResult>((await run.ObserveSuccessfullyAsync()).Result);
            Assert.Equal(trials, result.TrialCount.ToString());
            Assert.Equal(maxTurn, result.MaximumTurn.ToString());
        }

        foreach (var (trials, maxTurn) in new[] { ("1", "1"), ("20001", "1"), ("2", "0"), ("2", "21") })
        {
            using var run = new GoldfishFixture();
            await run.InitAsync(GoldfishParameters(trials, maxTurn));
            await AssertInvalidGoldfishSettingsAsync(run);
        }
    }

    /// <summary>Verifies that invalid settings are rejected before reservation, provider calls, or charging.</summary>
    [Fact]
    public async Task Goldfish_InvalidSettings_PreflightRejectedUncharged()
    {
        using var absent = new GoldfishFixture();
        await absent.InitAsync(GoldfishParameters(package: null));
        await AssertInvalidGoldfishSettingsAsync(absent);

        using var unknown = new GoldfishFixture();
        await unknown.InitAsync(GoldfishParameters(package: "unknown"));
        await AssertInvalidGoldfishSettingsAsync(unknown);

        using var noSeed = new GoldfishFixture();
        await noSeed.InitAsync(GoldfishParameters(), seed: null);
        await AssertInvalidGoldfishSettingsAsync(noSeed);

        using var fractional = new GoldfishFixture();
        await fractional.InitAsync(GoldfishParameters(trials: "2.5"));
        await AssertInvalidGoldfishSettingsAsync(fractional);
    }

    /// <summary>Verifies that a facts-provider failure consumes the reserved observation.</summary>
    [Fact]
    public async Task Goldfish_FactsFetchFailure_ChargedObservation()
    {
        using var run = new GoldfishFixture();
        await run.InitAsync(GoldfishParameters(), knowledgeSource: AgentProvider.ProductionCategories);
        run.FailFactsFetch();

        var (code, output) = await run.ObserveAsync();
        var state = run.State;
        var reservation = Assert.Single(state.Reservations);

        Assert.Equal(AgentCommandExitCodes.Rejected, code);
        Assert.Equal("ObservationFailed", output.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(1, run.ProviderCalls);
        Assert.Equal(AgentOperation.Observe, reservation.Operation);
        Assert.Equal(AgentReservationStatus.Failed, reservation.Status);
        Assert.Equal(1, state.GetChargedCost().Observations);
    }

    /// <summary>Verifies that a sealed run charges one observation and leaves its deck source unchanged.</summary>
    [Fact]
    public async Task Goldfish_ProdSealedRun_OneChargedObserveSourceUnchanged()
    {
        using var run = new GoldfishFixture();
        await run.InitAsync(GoldfishParameters(), knowledgeSource: AgentProvider.ProductionCategories);
        var sourceBefore = run.State.ObservationSource;
        var evidence = await run.ObserveSuccessfullyAsync();
        var state = run.State;
        var reservation = Assert.Single(state.Reservations);
        Assert.Equal(AgentOperation.Observe, reservation.Operation);
        Assert.Equal(AgentReservationStatus.Succeeded, reservation.Status);
        Assert.Equal(1, state.GetChargedCost().Observations);
        Assert.Equal(0, state.GetChargedCost().Proposals);
        Assert.Equal(sourceBefore, state.ObservationSource);
        Assert.Equal(AgentProvider.ProductionCategories, state.RunSpec.Authorization.KnowledgeSource);
        Assert.Equal("prod", evidence.Fingerprint.Source);
        Assert.Equal("goldfish", evidence.Tool);
        Assert.Equal(AgentGoldfishSimulator.SimulatorVersion, evidence.SolverVersion);
        Assert.False(string.IsNullOrWhiteSpace(evidence.ParameterHash));
        var result = Assert.IsType<AgentGoldfishResult>(evidence.Result);
        Assert.False(string.IsNullOrWhiteSpace(result.InputFingerprint));
        Assert.Equal(result.InputFingerprint, evidence.Fingerprint.LocalVersion);
        Assert.Equal(run.RevisionId.ToString("D"), result.VersionLabel);
        Assert.InRange(run.ProviderCalls, 1, AgentCostTable.MaxDeckToolNestedRequests);
        Assert.Equal(2, Assert.Single(run.FetchedBatches).Count);
    }

    /// <summary>Creates the fixture's Goldfish settings parameters.</summary>
    internal static Dictionary<string, string> GoldfishParameters(string trials = "2", string maxTurn = "1", string? package = "island")
    {
        var parameters = new Dictionary<string, string>
        {
            [AgentGoldfishSettings.TrialsParameter] = trials,
            [AgentGoldfishSettings.MaxTurnParameter] = maxTurn
        };
        if (package is not null)
        {
            parameters.Add(AgentGoldfishSettings.PackageParameter, package);
        }

        return parameters;
    }

    /// <summary>Asserts the invalid-input response and verifies it incurred no charge.</summary>
    private static async Task AssertInvalidGoldfishSettingsAsync(GoldfishFixture run)
    {
        var (code, output) = await run.ObserveAsync();
        Assert.Equal(AgentCommandExitCodes.Rejected, code);
        Assert.Equal(nameof(AgentErrorCode.InvalidRunInput), output.GetProperty("error").GetProperty("code").GetString());
        AssertGoldfishUncharged(run);
    }

    /// <summary>Asserts that no reservation, charge, or provider call was made.</summary>
    private static void AssertGoldfishUncharged(GoldfishFixture run)
    {
        var state = run.State;
        Assert.Empty(state.Reservations);
        Assert.Equal(0, state.GetChargedCost().Observations);
        Assert.Equal(0, state.GetChargedCost().Proposals);
        Assert.Equal(0, run.ProviderCalls);
    }

    /// <summary>Creates and observes a sealed Goldfish run against deterministic card facts.</summary>
    internal sealed class GoldfishFixture : IDisposable
    {
        private static readonly Guid CommanderId = new(1, 0, 0, new byte[8]);
        private static readonly Guid IslandId = new(2, 0, 0, new byte[8]);
        private static readonly TimeProvider Clock = new FixedClock();
        private readonly FixtureFacts _facts = new();

        internal string Root { get; } = Directory.CreateTempSubdirectory("deckflow-agent-goldfish-").FullName;
        internal string RunId { get; private set; } = string.Empty;
        internal Guid RevisionId { get; private set; }
        internal IReadOnlyList<IReadOnlyList<Guid>> FetchedBatches => _facts.FetchedBatches;
        internal int ProviderCalls => FetchedBatches.Count;
        internal AgentRunState State => AgentCommandException.Require(new AgentRunStore(Root, new Probe(), Clock).Open(RunId));

        /// <summary>Initializes the fixture's sealed run, settings, and source revision.</summary>
        internal async Task InitAsync(IReadOnlyDictionary<string, string> parameters, int? seed = 7,
            AgentProvider knowledgeSource = AgentProvider.Local)
        {
            var island = new AgentCardQuantity { CardId = IslandId, Quantity = 1 };
            var spec = new AgentCommandRunSpec
            {
                SchemaVersion = 1,
                Mode = AgentMode.Trim,
                PoolMode = AgentPoolMode.OriginalOnly,
                Commanders = [new AgentCommanderSlot { CardId = CommanderId, Slot = 1 }],
                InitialDeck = [new AgentCardQuantity { CardId = CommanderId, Zone = AgentZone.CommandZone, Quantity = 1 }, island],
                Constraints = new AgentConstraints
                {
                    RequiredPackages = [new AgentRequiredPackage { Id = "island", Cards = [island] }]
                },
                KnowledgeSource = knowledgeSource,
                Providers = knowledgeSource == AgentProvider.ProductionCategories
                    ? [new AgentProviderPermission { Provider = AgentProvider.Scryfall, AllowedData = [AgentProviderData.CardId] },
                        new AgentProviderPermission { Provider = AgentProvider.ProductionCategories, AllowedData = [AgentProviderData.CardName] }]
                    : [new AgentProviderPermission { Provider = AgentProvider.Scryfall, AllowedData = [AgentProviderData.CardId] }],
                ToolSettings = new AgentToolSettings { Parameters = parameters, Seed = seed },
                CanonicalCards = new Dictionary<Guid, AgentCommandRunSpec.CardIdentity>
                {
                    [CommanderId] = new() { Name = "Fixture Commander" },
                    [IslandId] = new() { Name = "Island" }
                }
            };
            var specPath = Path.Combine(Root, "spec.json");
            var budgetPath = Path.Combine(Root, "budget.json");
            File.WriteAllText(specPath, JsonSerializer.Serialize(spec, AgentCommandJson.Output));
            File.WriteAllText(budgetPath, """{"observations":10,"proposals":10,"acceptedRevisions":6,"durationMinutes":20}""");
            var (code, output) = await InvokeAsync("init", specPath, budgetPath);
            Assert.True(code == AgentCommandExitCodes.Ok, output.GetRawText());
            RunId = output.GetProperty("runId").GetString()!;
            RevisionId = output.GetProperty("revisionId").GetGuid();
            _facts.FetchedBatches.Clear();
        }

        /// <summary>Makes the fixture facts provider fail its next fetch path.</summary>
        internal void FailFactsFetch() => _facts.FailFetch = true;

        /// <summary>Invokes a Goldfish observation for the fixture revision.</summary>
        internal Task<(int Code, JsonElement Output)> ObserveAsync(params string[] args) =>
            InvokeAsync(["observe", RunId, RevisionId.ToString("D"), "goldfish", .. args]);

        /// <summary>Verifies success and deserializes the returned Goldfish evidence.</summary>
        internal async Task<AgentEvidence<AgentGoldfishResult>> ObserveSuccessfullyAsync()
        {
            var (code, output) = await ObserveAsync();
            Assert.True(code == AgentCommandExitCodes.Ok, output.GetRawText());
            return Assert.IsType<AgentEvidence<AgentGoldfishResult>>(
                output.GetProperty("data").Deserialize<AgentEvidence<AgentGoldfishResult>>(AgentCommandJson.Output));
        }

        /// <summary>Runs the selected agent command and captures its exit code and JSON.</summary>
        internal async Task<(int Code, JsonElement Output)> InvokeAsync(params string[] args)
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var root = new RootCommand
            {
                AgentCommands.Build(name => name == "MTG_DATA_DIR" ? Root : null, stdout, stderr, TextReader.Null,
                    Clock, new Probe(), CreateObservation, BuildCardResolutionServices)
            };
            var code = await AgentToolCommandLine.InvokeAsync(root, ["agent", .. args]);
            Assert.Equal(string.Empty, stderr.ToString());
            using var json = JsonDocument.Parse(stdout.ToString());
            return (code, json.RootElement.Clone());
        }

        /// <summary>Constructs the Goldfish observer using the fixture's dependencies.</summary>
        private AgentObservationSession CreateObservation(AgentRunStore store, string runId, string root) =>
            new(store, runId, root, null, Clock, _ => null, async (invocation, invoke, _, token) =>
            {
                Assert.Equal(AgentKnowledgeSource.Local, invocation.KnowledgeSource);
                using var services = BuildCardResolutionServices();
                var outcome = await invoke(services, token);
                return new AgentToolEnvelope
                {
                    Ok = outcome.ErrorMessage is null,
                    Tool = invocation.Tool,
                    KnowledgeSource = "local",
                    Data = outcome.Data
                };
            });

        /// <summary>Builds the card-resolution services backed by fixture facts.</summary>
        private ServiceProvider BuildCardResolutionServices() => new ServiceCollection()
            .AddSingleton<IAgentCommanderFacts>(_facts)
            .AddSingleton<IAgentCardFacts>(_facts)
            .BuildServiceProvider();

        /// <summary>Removes the temporary directory used by the sealed-run fixture.</summary>
        public void Dispose() => Directory.Delete(Root, recursive: true);

        /// <summary>Provides test card facts and records the batches requested by the observer.</summary>
        private sealed class FixtureFacts : IAgentCommanderFacts, IAgentCardFacts
        {
            internal bool FailFetch { get; set; }
            internal List<IReadOnlyList<Guid>> FetchedBatches { get; } = [];

            /// <summary>Returns the fixture's known facts for the requested card IDs.</summary>
            public AgentCommanderFacts? GetFacts(Guid cardId) => cardId == CommanderId
                ? new AgentCommanderFacts { TypeLine = "Legendary Creature — Human", OracleText = "", Keywords = [], FaceTexts = [] }
                : null;

            /// <summary>Resolves test cards while recording the batch seen by the provider.</summary>
            public Task<IReadOnlyList<AgentCardFacts>?> ResolveAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
            {
                FetchedBatches.Add(ids.ToArray());
                if (FailFetch)
                {
                    return Task.FromResult<IReadOnlyList<AgentCardFacts>?>(null);
                }

                var legalities = new Dictionary<string, string> { ["commander"] = "legal" };
                IReadOnlyList<AgentCardFacts> facts = ids.Select(id => new AgentCardFacts
                {
                    CardId = id,
                    Name = id == IslandId ? "Island" : "Fixture Commander",
                    TypeLine = id == IslandId ? "Basic Land — Island" : "Legendary Creature — Human",
                    ManaCost = id == IslandId ? null : "{U}",
                    OracleText = id == IslandId ? "{T}: Add {U}." : "",
                    ColorIdentity = ["U"],
                    Legalities = legalities
                }).ToArray();
                return Task.FromResult<IReadOnlyList<AgentCardFacts>?>(facts);
            }

            /// <summary>Rejects any unexpected rulings lookup during a Goldfish observation.</summary>
            public Task<AgentCardRulings?> GetRulingsAsync(Guid canonicalId, CancellationToken cancellationToken) =>
                throw new InvalidOperationException("Goldfish does not fetch rulings.");
        }

        /// <summary>Reports a supported local fixed volume for run-root validation.</summary>
        private sealed class Probe : IAgentRunRootProbe
        {
            /// <summary>Returns the fixture's local fixed-volume classification.</summary>
            public AgentRunRootVolume GetVolume(string fullPath) => AgentRunRootVolume.LocalFixedNtfs;
        }

        /// <summary>Provides a stable current time for observation and accounting assertions.</summary>
        private sealed class FixedClock : TimeProvider
        {
            /// <summary>Returns the clock's fixed UTC instant.</summary>
            public override DateTimeOffset GetUtcNow() => new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
        }
    }

    /// <summary>Creates a card with deterministic fixture identity and modeled characteristics.</summary>
    private static AgentGoldfishDeckCard Card(
        int id, string? cost, string type = "Artifact", string text = "", int quantity = 1)
    {
        var facts = new AgentCardFacts
        {
            CardId = new Guid(id, 0, 0, new byte[8]),
            Name = $"Fixture card {id}",
            ManaCost = cost,
            TypeLine = type,
            OracleText = text
        };
        return new AgentGoldfishDeckCard(facts.CardId, quantity, facts, AgentGoldfishEffectParser.Parse(facts), false);
    }

    /// <summary>Creates a fixture land that produces the supplied colors.</summary>
    private static AgentGoldfishDeckCard Land(int id, string symbols, int quantity = 1) =>
        Card(id, null, "Land", $"{{T}}: Add {symbols}.", quantity);

    /// <summary>Creates a fixture tutor that routes its selected card to hand.</summary>
    private static AgentGoldfishDeckCard HandTutor(int id, string cost) =>
        Card(id, cost, "Sorcery", "Search your library for a card, put it into your hand, then shuffle.");

    /// <summary>Creates an additional fixture deck copy with its own slot identity.</summary>
    private static AgentGoldfishCardCopy Copy(AgentGoldfishDeckCard card, int index = 0) => new(card.CardId, index);

    /// <summary>Creates a required package from the supplied fixture cards.</summary>
    private static AgentRequiredPackage Package(params AgentGoldfishDeckCard[] cards) => new()
    {
        Id = "fixture-package",
        Cards = cards.Select(card => new AgentCardQuantity { CardId = card.CardId, Quantity = 1 }).ToArray()
    };

    #endregion
}
