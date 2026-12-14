using DeckFlow.Core.Agent;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed class AgentGoldfishTests
{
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

    #endregion
}
