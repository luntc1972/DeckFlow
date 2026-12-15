using DeckFlow.Core.Agent;
using DeckFlow.Core.Manabase;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Xunit;
using static DeckFlow.Core.Tests.Agent.Fixtures.AgentCastabilityFixture;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentCastabilityTests
{
    [Fact]
    public void Castability_Deterministic_SameRevision()
    {
        var fixture = Create([Spell("Divination", "{2}{U}", 3)], filler: 62);
        AgentCastabilityResult first = fixture.Measure();
        AgentCastabilityResult second = fixture.Measure();

        Assert.NotNull(first.Value);
        Assert.Equal(first.Value, second.Value);
        Assert.Equal(Assert.Single(first.Rows).CastPercent, Assert.Single(second.Rows).CastPercent);

        AgentGoalMeasurement measurement = AgentCastabilityMeasure.CreateMeasurement(
            fixture.Spec, fixture.Revision, first, DateTimeOffset.UnixEpoch);
        var evidence = Assert.IsType<AgentEvidence<AgentGoalObservation>>(measurement.Evidence);
        Assert.Equal("goal-castability", evidence.Tool);
        Assert.Equal(fixture.Revision.RevisionId, evidence.DeckRevisionId);
        Assert.Equal(fixture.Revision.IntentRevisionId, evidence.IntentRevisionId);
        Assert.Equal(fixture.Spec.ToolSettings, evidence.Settings);
        Assert.Null(evidence.Fingerprint.LocalContentHash);
        Assert.Equal(first.Value, evidence.Result!.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Castability_ExcludesExplicitNeverAndConditional(bool withInferredSnapshot)
    {
        var fixture = Create([
            Spell("Divination", "{2}{U}", 3),
            Spell("Ponder", "{U}", 1),
            Spell("Preordain", "{U}", 1),
        ]);
        Guid retained = fixture.CardId("Preordain");
        AgentRunSpec spec = fixture.Spec with
        {
            CardIntents = [
                Intent(fixture.CardId("Divination"), AgentCastIntent.Never),
                Intent(fixture.CardId("Ponder"), AgentCastIntent.Conditional),
            ],
        };
        AgentDeckRevision revision = fixture.Revision;
        if (withInferredSnapshot)
        {
            var snapshot = new AgentIntentRevision
            {
                RevisionId = Id(103),
                DeckRevisionId = revision.RevisionId,
                Reason = "The card may be held for a later turn.",
                EvidenceIds = [Id(104)],
                InferredIntents = [Intent(retained, AgentCastIntent.Never) with { Authority = AgentAuthority.Model }],
            };
            var model = Assert.IsType<AgentIntentModel>(new AgentIntentModel(spec).Revise(revision, snapshot).Value);
            revision = revision with { IntentRevisionId = Assert.Single(model.Revisions).RevisionId };
        }

        AgentCastabilityResult result = AgentCastabilityMeasure.Measure(spec, revision, fixture.Facts, fixture.Names);

        Assert.Equal("Preordain", Assert.Single(result.Rows).Name);
    }

    [Fact]
    public void Castability_XCostSpellExcluded()
    {
        var fixture = Create([Spell("Blue Sun's Zenith", "{X}{U}{U}{U}", 3), Spell("Ponder", "{U}", 1)]);

        Assert.Equal("Ponder", Assert.Single(fixture.Measure().Rows).Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Castability_NoPrintedCost_ExcludesSpellWithoutChangingMean(string? manaCost)
    {
        ScryfallCardData paid = Spell("Duress", "{B}", 1);
        ScryfallCardData noCost = Spell("Ancestral Vision", "", 0) with { ManaCost = manaCost };
        var baseline = Create([paid], filler: 62);
        var withNoCost = Create([paid, noCost], filler: 61);

        AgentCastabilityResult result = withNoCost.Measure();

        Assert.Equal(paid.Name, Assert.Single(result.Rows).Name);
        Assert.Equal(baseline.Measure().Value, result.Value);
    }

    [Fact]
    public void Castability_FrontFaceWithoutPrintedCost_ExcludesSpell()
    {
        ScryfallCardData noCost = Spell("No Cost // Back", "{0}", 0) with
        {
            CardFaces = [
                new ScryfallFaceData { Name = "No Cost", TypeLine = "Sorcery" },
                new ScryfallFaceData { Name = "Back", ManaCost = "{U}", TypeLine = "Sorcery" },
            ],
        };

        AgentCastabilityResult result = Create([noCost]).Measure();

        Assert.Null(result.Value);
        Assert.Empty(result.Rows);
    }

    [Fact]
    public void Castability_PrintedZero_IncludesSpell()
    {
        var fixture = Create([Spell("Mox Opal", "{0}", 0, "Legendary Artifact")]);

        Assert.Equal("Mox Opal", Assert.Single(fixture.Measure().Rows).Name);
    }

    [Fact]
    public void Castability_OnlyManaSourceSpells_Measured()
    {
        var fixture = Create([Spell("Sol Ring", "{1}", 1, "Artifact", "{T}: Add {C}{C}.") with { ProducedMana = ["C"] }]);
        Assert.True(Assert.Single(fixture.ClassifyReference().Spells).IsManaSource);

        AgentCastabilityResult result = fixture.Measure();

        Assert.Equal("Sol Ring", Assert.Single(result.Rows).Name);
        Assert.NotNull(result.Value);
    }

    [Fact]
    public void Castability_OnlyCommandersOrExcluded_Omitted()
    {
        var fixture = Create([Spell("Ponder", "{U}", 1)], [BlueCommander()]);
        var spec = fixture.Spec with
        {
            CardIntents = [Intent(fixture.CardId("Ponder"), AgentCastIntent.Never)],
        };

        AgentCastabilityResult result = AgentCastabilityMeasure.Measure(spec, fixture.Revision, fixture.Facts, fixture.Names);

        Assert.Empty(result.Rows);
        Assert.Null(result.Value);
        Assert.Equal("no eligible spells", result.OmissionReason);
        Assert.Equal(result.OmissionReason, AgentCastabilityMeasure.CreateMeasurement(
            spec, fixture.Revision, result, DateTimeOffset.UnixEpoch).OmissionReason);
    }

    [Fact]
    public void Castability_ValueInPercentRange()
    {
        var fixture = Create([Spell("Ponder", "{U}", 1), Spell("Giant Growth", "{G}", 1, "Instant")], filler: 61);

        AgentCastabilityResult result = fixture.Measure();

        Assert.Equal(2, result.Rows.Count);
        decimal value = Assert.IsType<decimal>(result.Value);
        Assert.InRange(value, 0m, 100m);
        Assert.Equal(result.Rows.Average(row => (decimal)row.CastPercent), value);
    }

    [Theory]
    [InlineData("Ponder")]
    [InlineData("Island")]
    [InlineData("Talrand, Sky Summoner")]
    public void Castability_PartialFacts_Omitted(string missingCard)
    {
        var fixture = Create([Spell("Ponder", "{U}", 1)], [BlueCommander()]);
        Guid missingId = fixture.CardId(missingCard);
        var partial = fixture.Facts.Where(pair => pair.Key != missingId).ToDictionary(pair => pair.Key, pair => pair.Value);

        AgentCastabilityResult result = AgentCastabilityMeasure.Measure(
            fixture.Spec, fixture.Revision, partial, fixture.Names);

        Assert.Null(result.Value);
        Assert.Equal("card facts incomplete", result.OmissionReason);
    }

    [Fact]
    public void Castability_BoardScaledCost_MatchesAnalyzerEligibility()
    {
        var fixture = Create([
            Spell("Blasphemous Act", "{8}{R}", 9, "Sorcery",
                "This spell costs {1} less to cast for each creature on the battlefield. Destroy all creatures."),
            Spell("Ponder", "{U}", 1),
        ]);
        ManabaseDeck reference = fixture.ClassifyReference();
        Assert.Contains(reference.Spells, spell => spell.IsBoardScaledCost && !spell.IsCostOverridden);

        string[] expected = ManabaseAnalyzer.Analyze(reference, ManabaseMode.Casual)
            .Castability.Select(row => row.Name).ToArray();
        Assert.Equal(new[] { "Ponder" }, expected);
        Assert.Equal(expected, fixture.Measure().Rows.Select(row => row.Name).ToArray());
    }

    [Fact]
    public void HasScorableCost_BoardScaledCostOverridden_RemainsEligible()
    {
        var fixture = Create([Spell("Blasphemous Act", "{8}{R}", 9, "Sorcery",
            "This spell costs {1} less to cast for each creature on the battlefield. Destroy all creatures.")]);
        SpellRequirement spell = Assert.Single(fixture.ClassifyReference().Spells);
        AgentCardFacts facts = fixture.Facts[fixture.Revision.Entries[0].CardId];

        Assert.False(AgentCastabilityMeasure.HasScorableCost(spell, facts));
        Assert.True(AgentCastabilityMeasure.HasScorableCost(spell with { IsCostOverridden = true }, facts));
    }

    [Fact]
    public void Castability_ReducerSensitiveSpell_MatchesAnalyzer()
    {
        const string target = "Benthic Giant";
        var fixture = Create([
            Spell("Cloud Key", "{3}", 3, "Artifact", "Creature spells you cast cost {1} less to cast."),
            Spell(target, "{5}{U}", 6, "Creature — Giant"),
        ], [BlueCommander(), Spell("Kraum, Ludevic's Opus", "{3}{U}{R}", 5, "Legendary Creature")], filler: 62);
        ManabaseDeck reference = fixture.ClassifyReference();

        Assert.Equal(2, reference.CommanderCount);
        Assert.Single(reference.CostReduction);
        CardCastability row = AssertMatchesAnalyzer(fixture, reference, target);
        Assert.Equal(5, row.OnCurveTurn);
    }

    [Fact]
    public void Castability_ConditionalMox_MatchesAnalyzer()
    {
        const string target = "Giant Growth";
        var mox = Spell("Mox Opal", "{0}", 0, "Legendary Artifact",
            "Metalcraft — {T}: Add one mana of any color. Activate only if you control three or more artifacts.")
            with
        { ProducedMana = ["W", "U", "B", "R", "G"] };
        var fixture = Create([mox, Spell(target, "{G}", 1, "Instant")], filler: 61);
        ManabaseDeck reference = fixture.ClassifyReference();

        Assert.False(Assert.Single(reference.Sources, source => source.Name == mox.Name).EntersUntapped);
        CardCastability row = AssertMatchesAnalyzer(fixture, reference, target);
        Assert.Equal(0, row.CastPercent);
    }

    [Fact]
    public void Castability_SpellFrontLandBack_CountsAsSource_MatchesAnalyzer()
    {
        const string target = "Sign in Blood";
        var modal = new ScryfallCardData
        {
            Name = "Malakir Rebirth // Malakir Mire",
            Layout = "modal_dfc",
            ProducedMana = ["B"],
            CardFaces = [
                new ScryfallFaceData { Name = "Malakir Rebirth", ManaCost = "{B}", TypeLine = "Instant" },
                new ScryfallFaceData
                {
                    Name = "Malakir Mire", TypeLine = "Land",
                    OracleText = "Malakir Mire enters tapped.\n{T}: Add {B}.",
                },
            ],
        };
        var fixture = Create([modal, Spell(target, "{1}{B}", 2)], filler: 61);
        ManabaseDeck reference = fixture.ClassifyReference();

        ManaSource source = Assert.Single(reference.Sources, candidate => candidate.Name == modal.Name);
        Assert.True(source.IsLand);
        Assert.Contains(ManaColor.Black, source.Produces);
        CardCastability row = AssertMatchesAnalyzer(fixture, reference, target);
        Assert.True(row.CastPercent > 0);
    }

    [Theory]
    [InlineData("transform", false)]
    [InlineData("modal_dfc", true)]
    public void Castability_LandBackFace_CountsAsLandOnlyForModalLayout(string layout, bool isLand)
    {
        const string name = "Search for Azcanta // Azcanta, the Sunken Ruin";
        var facts = new AgentCardFacts
        {
            CardId = Guid.NewGuid(),
            Name = name,
            Layout = layout,
            ProducedMana = ["U"],
            Faces = [
                new AgentCardFaceFacts { Name = "Search for Azcanta", ManaCost = "{1}{U}", TypeLine = "Legendary Enchantment" },
                new AgentCardFaceFacts { Name = "Azcanta, the Sunken Ruin", TypeLine = "Legendary Land", OracleText = "{T}: Add {U}." },
            ],
        };
        CardFact card = AgentCastabilityManabase.ToCardFact(
            new AgentCardQuantity { CardId = facts.CardId, Quantity = 1, Zone = AgentZone.MainDeck }, facts, name, ["U"]);

        ManabaseDeck deck = AgentCastabilityManabase.Classify([card]);

        Assert.Equal(name, Assert.Single(deck.Spells).Name);
        Assert.Equal(isLand, card.HasLandFace);
        Assert.Equal(isLand, deck.Sources.Any(source => source.Name == name && source.IsLand));
    }

    [Fact]
    public void Castability_ProducedManaSupplied_PrefersFactsOverTextInference()
    {
        var facts = new AgentCardFacts
        {
            CardId = Guid.NewGuid(),
            Name = "Test Land",
            TypeLine = "Land",
            OracleText = "{T}: Add {U}.",
            ProducedMana = ["B"],
        };
        var entry = new AgentCardQuantity { CardId = facts.CardId, Quantity = 1, Zone = AgentZone.MainDeck };

        CardFact supplied = AgentCastabilityManabase.ToCardFact(entry, facts, facts.Name, ["U", "B"]);
        CardFact empty = AgentCastabilityManabase.ToCardFact(entry, facts with { ProducedMana = [] }, facts.Name, ["U", "B"]);
        CardFact absent = AgentCastabilityManabase.ToCardFact(entry, facts with { ProducedMana = null }, facts.Name, ["U", "B"]);

        Assert.Equal("B", Assert.Single(supplied.ProducedMana));
        Assert.Empty(empty.ProducedMana);
        Assert.Equal("U", Assert.Single(absent.ProducedMana));
    }

    private static CardCastability AssertMatchesAnalyzer(
        AgentCastabilityFixture fixture, ManabaseDeck reference, string cardName)
    {
        CardCastability expected = Assert.Single(ManabaseAnalyzer.Analyze(reference, ManabaseMode.Casual)
            .Castability, row => row.Name == cardName);
        CardCastability actual = Assert.Single(fixture.Measure().Rows, row => row.Name == cardName);
        Assert.Equal(expected.OnCurveTurn, actual.OnCurveTurn);
        Assert.Equal(expected.CastPercent, actual.CastPercent);
        return actual;
    }

    private static ScryfallCardData BlueCommander()
        => Spell("Talrand, Sky Summoner", "{2}{U}{U}", 4, "Legendary Creature") with { ColorIdentity = ["U"] };

    private static AgentCardIntent Intent(Guid cardId, AgentCastIntent castIntent)
        => new() { CardId = cardId, CastIntent = castIntent, Authority = AgentAuthority.User };
}
