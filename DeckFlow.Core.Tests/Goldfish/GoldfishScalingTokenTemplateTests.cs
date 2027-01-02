using System.Text.Json;
using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using Xunit;
using static DeckFlow.Core.Tests.Goldfish.GoldfishCardProfilerTests;
using static DeckFlow.Core.Tests.Goldfish.GoldfishMerchantTests;

namespace DeckFlow.Core.Tests.Goldfish;

public sealed class GoldfishScalingTokenTemplateTests
{
    private const string Gnome = "When Scout enters, create a white Gnome Soldier artifact creature token with "
        + "\"This token's power and toughness are each equal to the number of artifacts and/or creatures you control.\"";
    private const string Grant = "I — This Saga gains \"{3}, {T}: Create a 0/0 colorless Construct artifact creature token "
        + "with 'This token gets +1/+1 for each artifact you control.'\"";

    [Fact]
    public void CreateToken_Factories_CompileDataInsteadOfFixedTokenKinds()
    {
        var factory = Profile(Gnome, "gnomeSoldier");
        var token = Assert.Single(Assert.Single(factory.Rules).Actions).Token;
        Assert.NotNull(token);
        Assert.False(typeof(GoldfishScalingToken).IsEnum);
    }

    [Fact]
    public void Profile_RenamedGnomeSource_RequiresMatchingKindAndCompleteQuotedText()
    {
        var card = Profile(Gnome, "gnomeSoldier");
        Assert.Equal(GoldfishScalingToken.All["gnomeSoldier"], Assert.Single(Assert.Single(card.Rules).Actions).Token);
        Assert.Throws<InvalidDataException>(() => Profile(Gnome, "construct"));
        Assert.Throws<InvalidDataException>(() => Profile(Gnome.Replace("and/or", "and"), "gnomeSoldier"));
    }

    [Theory]
    [InlineData("blue", "purple")]
    [InlineData("bird", "Bird")]
    [InlineData("creature", "permanent")]
    [InlineData("creature", "creature\",\"creature")]
    [InlineData("Scout", "Bird")]
    [InlineData("colors", "color")]
    [InlineData("subtypes", "colors")]
    public void CompileTokens_InvalidTemplate_FailsBeforePlay(string from, string replacement)
    {
        const string json = """
            {"tokens":[{"id":"bird","colors":["blue"],"subtypes":["Bird","Scout"],"countAnyOf":["creature"]}]}
            """;
        using var input = JsonDocument.Parse(json.Replace(from, replacement));
        Assert.Throws<InvalidDataException>(() => GoldfishCardRuleReader.CompileScalingTokens(input.RootElement));
    }

    [Fact]
    public void Load_SagaGrant_RequiresExactNestedQuoteTextAndCost()
    {
        Assert.True(LocalRules(Saga(Grant)).HasSagaDefinition("Old Town"));
        foreach (string line in new[] { Grant.Replace('\'', '"'), Grant.Replace("+1/+1", "+2/+2"), Grant.Replace("{3}", "{2}") })
        {
            var error = Assert.Throws<InvalidDataException>(() => LocalRules(Saga(line)));
            Assert.Contains("saga.chapters[0].line", error.Message);
        }
    }

    [Fact]
    public void Load_DisabledFactory_DoesNotRemoveSharedInstruction()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "factory.json"), """
                { "card": "Urza, Lord High Artificer", "enabled": false }
                """);
            File.WriteAllText(Path.Combine(folder.FullName, "saga.json"), Saga(Grant));
            Assert.True(GoldfishCardRules.Load(folder.FullName).HasSagaDefinition("Old Town"));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Load_ConflictingIncompleteOrMalformedTemplates_ReportsEachProblem()
    {
        static GoldfishCardRuleReader.Definition Factory(string path, string line, GoldfishScalingToken kind)
        {
            var create = new GoldfishRuleAction(GoldfishOperation.CreateToken) { Token = kind };
            return new(path, "Scout", "Test.", true, [new(line, GoldfishRuleEvent.Enters, null, [create])], "", false);
        }

        var errors = new List<string>();
        _ = new GoldfishScalingTokenTemplates(
        [
            Factory("first", Gnome, GoldfishScalingToken.All["gnomeSoldier"]),
            Factory("second", Gnome.Replace("and/or", "and"), GoldfishScalingToken.All["gnomeSoldier"]),
            Factory("other", Gnome, GoldfishScalingToken.All["construct"]),
            Factory("broken", "When Scout enters, create a token.", GoldfishScalingToken.All["construct"]),
        ], errors);
        Assert.Equal(4, errors.Count);
        Assert.Contains(errors, error => error.Contains("second — conflicting"));
        Assert.Contains(errors, error => error.Contains("other — conflicting"));
        Assert.Contains(errors, error => error.Contains("broken — expected"));
        Assert.Contains(errors, error => error.Contains("Missing bundled scaling token description for construct"));
    }

    [Fact]
    public void Load_ChangedLocalFactory_DoesNotInvalidateIndependentSaga()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var assembly = typeof(GoldfishCardRules).Assembly;
            string resource = Assert.Single(assembly.GetManifestResourceNames(), path =>
                path.EndsWith(".urza-lord-high-artificer.json", StringComparison.Ordinal));
            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            var edited = System.Text.Json.Nodes.JsonNode.Parse(reader.ReadToEnd())!;
            edited["artifactMana"]!.AsObject().Remove("shared");
            var entry = edited["rules"]![0]!;
            entry["line"] = entry["line"]!.GetValue<string>().Replace("+1/+1", "+2/+2");
            File.WriteAllText(Path.Combine(folder.FullName, "factory.json"), edited.ToJsonString());
            File.WriteAllText(Path.Combine(folder.FullName, "saga.json"), Saga(Grant));
            var error = Assert.Throws<InvalidDataException>(() => GoldfishCardRules.Load(folder.FullName));
            Assert.Contains("factory.json", error.Message);
            Assert.DoesNotContain("saga.json", error.Message);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static string Saga(string line) =>
        JsonSerializer.Serialize(new
        {
            card = "Old Town",
            note = "Granted token ability.",
            saga = new
            {
                chapters = new[] { new { number = 1, line, action = "grantLandActivation", cost = "{3}", tap = true, kind = "construct" } },
            },
        });

    private static GoldfishCard Profile(string oracle, string token)
    {
        var rules = LocalRules(JsonSerializer.Serialize(new
        {
            card = "Scout",
            note = "Scaling token.",
            rules = new[] { new { line = Gnome, when = "enters", @do = new[] { new { action = "createToken", token } } } },
        }));
        var deck = GoldfishCardProfiler.Profile([
            new DeckCardEntry { Card = Card("Leader", "Legendary Creature", ""), IsCommander = true, Quantity = 1 },
            new DeckCardEntry { Card = Card("Scout", "Creature", oracle), Quantity = 1 },
            new DeckCardEntry { Card = Card("Filler", "Artifact", ""), Quantity = 59 },
        ], cardRules: rules);
        return deck.Library.Single(c => c.Name == "Scout");
    }
}
