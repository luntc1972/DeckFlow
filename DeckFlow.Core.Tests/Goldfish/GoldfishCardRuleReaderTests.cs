using DeckFlow.Core.Goldfish;
using DeckFlow.Core.Manabase;
using Xunit;

namespace DeckFlow.Core.Tests.Goldfish;

/// <summary>Exercises author files, ownership and snapshot isolation against the public profiler.</summary>
public sealed class GoldfishCardRuleReaderTests : IDisposable
{
    private const string Line = "When Scout enters, consult the stars.";
    private const string Other = "Consult the moon.";
    private const string Transmute = "Transmute {1}{U}{U}";
    private const string FileText = """
        {
          "card":"Scout", "note":"Find an artifact.",
          "rules":[{"line":"When Scout enters, consult the stars.", "when":"enters",
            "do":[{"action":"searchLibrary","find":{"types":["artifact"]},"to":"hand"}]}]
        }
        """;

    private const string TokenRule = """
        {
          "card":"Scout", "note":"Create a token.",
          "rules":[{"line":"When Scout enters, create a token with \"This token gets +1/+1 for each artifact you control.\"",
            "when":"enters","do":[{"action":"createToken","token":"construct"}]}]
        }
        """;

    private const string Listener = """
        {
          "card":"Scout", "note":"Gain life.",
          "rules":[{"line":"Whenever another creature enters, you may gain 1 life.",
            "when":"otherCreatureEnters","controller":"any",
            "do":[{"action":"gainLife","count":1,"choice":"accept"}]}]
        }
        """;

    private const string CastCounter = """
        {
          "card":"Scout", "note":"Count spells.",
          "rules":[{"line":"Whenever you cast a noncreature spell, consult the stars.",
            "when":"castSpell","spell":{"noncreature":true},
            "do":[{"action":"addSourceCounters","counter":"power","count":1}]}]
        }
        """;

    private const string Payment = """
        {
          "card":"Scout", "note":"Draw unless paid.",
          "rules":[{"line":"Whenever an opponent casts a spell, draw a card unless that player pays {1}.",
            "when":"opponentCastsSpell","scope":"any",
            "do":[{"action":"drawUnlessPaid","cost":1,"choice":"required"}]}]
        }
        """;

    [Fact]
    public void Profile_QuotedLocalToken_RequiresEntireFrontLine()
    {
        string printed = ParseSingleRule(TokenRule).Line;
        var card = Deck(Read(TokenRule), Entry(printed)).Library[0];
        Assert.Equal(printed, Assert.Single(card.Rules).Line);
        Assert.Equal(printed, Assert.Single(card.Lines).Text);
        var shortened = TokenRule.Replace(printed.Replace("\"", "\\\""), GoldfishCardProfiler.RuleLine(printed));
        Assert.Throws<InvalidDataException>(() => Deck(Read(shortened), Entry(printed)));
        Assert.Throws<InvalidDataException>(() => Deck(Read(TokenRule), Entry(printed.Replace("+1/+1", "+2/+2"))));
    }

    [Fact]
    public void Profile_NewSourceWithPrintedConstruct_ClaimsOnlyMatchingTemplate()
    {
        var json = TokenRule.Replace("create a token", "create a 0/0 colorless Construct artifact creature token");
        string line = ParseSingleRule(json).Line;

        var card = Deck(Read(json), Entry(line, "Creature")).Library[0];

        Assert.Equal(GoldfishScalingToken.Construct, Assert.Single(Assert.Single(card.Rules).Actions).Token);
        Assert.DoesNotContain(card.Effects, effect => effect.Kind == GoldfishCard.EffectKind.Tokens);
        var wrong = Read(json.Replace("construct", "gnomeSoldier"));
        Assert.Throws<InvalidDataException>(() => Deck(wrong, Entry(line, "Creature")));
    }

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();

    /// <summary>Removes temporary author files.</summary>
    public void Dispose() => _folder.Delete(true);

    private GoldfishCardRules Read(string text = FileText)
    {
        File.WriteAllText(Path.Combine(_folder.FullName, "pilot.json"), text);
        return GoldfishCardRules.Load(_folder.FullName);
    }

    private static DeckCardEntry Entry(string oracle = Line, string type = "Artifact", string name = "Scout") =>
        new() { Card = GoldfishCardProfilerTests.Card(name, type, oracle), Quantity = 1 };

    private static GoldfishDeck Deck(GoldfishCardRules snapshot, DeckCardEntry entry) =>
        GoldfishCardProfiler.Profile([Entry(name: "Captain") with { IsCommander = true },
            entry, Entry(name: "Filler") with { Quantity = 59 }], cardRules: snapshot);

    [Fact]
    public void Read_CastCounter_DefaultsToOwnNoncreatureSpells()
    {
        var rule = ParseSingleRule(CastCounter);
        Assert.Equal("you", rule.Controller);
        Assert.True(rule.Spell!.Matches(new GoldfishCard { Name = "Spell" }));
        Assert.False(rule.Spell.Matches(new GoldfishCard { Name = "Creature", IsCreature = true }));
    }

    [Theory]
    [InlineData("power", "shield", ".counter")]
    [InlineData("\"count\":1", "\"count\":0", ".count")]
    [InlineData("\"count\":1", "\"count\":101", ".count")]
    [InlineData("\"spell\":", "\"controller\":\"team\",\"spell\":", ".controller")]
    [InlineData("\"noncreature\":true", "\"noncreature\":\"true\"", ".noncreature")]
    [InlineData("\"noncreature\":true", "\"noncreature\":true,\"types\":[\"creature\"]", ".noncreature")]
    [InlineData("\"noncreature\":true", "\"noncreature\":true,\"anyOf\":[{\"types\":[\"creature\"]}]", ".noncreature")]
    public void Load_BadSourceCounterRule_ReportsField(string before, string after, string field)
    {
        Assert.Contains(field, Assert.Throws<InvalidDataException>(() => Read(CastCounter.Replace(before, after))).Message);
    }

    [Theory]
    [InlineData("charge")]
    [InlineData("loyalty")]
    public void Bind_WrongCounterForCreature_RejectsRule(string counter)
    {
        var rules = Read(CastCounter.Replace("power", counter));
        Assert.Contains(".counter", Assert.Throws<InvalidDataException>(() => Deck(rules,
            Entry("Whenever you cast a noncreature spell, consult the stars.", "Creature"))).Message);
    }

    [Fact]
    public void Load_UnsupportedAction_ReportsActionWithoutUnrelatedTokenErrors()
    {
        var error = Assert.Throws<InvalidDataException>(() => Read(Payment.Replace("drawUnlessPaid", "addChargeCounters")));
        Assert.Contains(".action", error.Message);
        Assert.DoesNotContain(".token", error.Message);
    }

    [Fact]
    public void Load_MultipleInvalidFields_ListsAllPaths()
    {
        var error = Assert.Throws<InvalidDataException>(() => Read(FileText.Replace("\"hand\"", "\"hnad\"")
            .Replace("\"artifact\"", "\"object\"").Replace("\"note\"", "\"x\":3, \"x\":4, \"note\"")));
        Assert.Contains("pilot.json", error.Message);
        Assert.Contains("rules[0].do[0].to", error.Message);
        Assert.Contains("rules[0].do[0].find.types[0]", error.Message);
        Assert.Contains("duplicate field", error.Message);
        Assert.Contains("unknown field", error.Message);
    }

    [Theory]
    [InlineData("enters\"", "continuous\"", ".action")]
    [InlineData("\"hand\"", "\"battlefieldTapped\"", ".find")]
    [InlineData("\"artifact\"", "true", ".types[0]")]
    [InlineData("\"to\":", "\"tapped\":true,\"to\":", ".tapped")]
    [InlineData("\"find\":", "\"find\":{},\"find\":", "duplicate field")]
    [InlineData("searchLibrary", "lookAtTop", ".count")]
    [InlineData("searchLibrary", "addPowerCounters", ".action")]
    public void Load_InvalidContract_RejectsFile(string before, string after, string field)
    {
        var error = Assert.Throws<InvalidDataException>(() => Read(FileText.Replace(before, after)));
        Assert.Contains(field, error.Message);
    }

    private static GoldfishCardRule ParseSingleRule(string json)
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        var errors = new List<string>();
        var definition = new GoldfishCardRuleReader("pilot.json", errors).Read(stream, local: true);
        Assert.Empty(errors);
        return Assert.Single(definition!.Rules);
    }

    [Theory]
    [InlineData("food")]
    [InlineData("treasure")]
    public void Read_NoncreatureResourceRule_AcceptsFixedCount(string token)
    {
        var rule = ParseSingleRule(Payment.Replace("\"any\"", "\"noncreature\"")
            .Replace("\"drawUnlessPaid\",\"cost\":1,\"choice\":\"required\"", $"\"createToken\",\"token\":\"{token}\",\"count\":2"));
        Assert.Equal("noncreature", rule.Scope);
        Assert.Equal(2, Assert.Single(rule.Actions).Count);
    }

    [Theory]
    [InlineData("createToken", ",\"token\":\"construct\",\"count\":1", ".token")]
    [InlineData("createToken", ",\"token\":\"food\",\"count\":0", ".count")]
    [InlineData("createToken", ",\"token\":\"treasure\"", ".count")]
    [InlineData("drainCaster", ",\"count\":101", ".count")]
    [InlineData("recruit", ",\"count\":1", ".count")]
    public void Load_InvalidFixedOpponentAction_RejectsField(string action, string fields, string path)
    {
        var text = Payment.Replace("\"drawUnlessPaid\",\"cost\":1,\"choice\":\"required\"", $"\"{action}\"{fields}");
        Assert.Contains(path, Assert.Throws<InvalidDataException>(() => Read(text)).Message);
    }

    [Theory]
    [InlineData("construct")]
    [InlineData("gnomeSoldier")]
    public void Read_CreateToken_PreservesTokenAndQuotedAbility(string token)
    {
        var rule = ParseSingleRule(TokenRule.Replace("construct", token));
        Assert.Equal("When Scout enters, create a token with \"This token gets +1/+1 for each artifact you control.\"", rule.Line);
        Assert.Equal(GoldfishRuleEvent.Enters, rule.When);
        var action = Assert.Single(rule.Actions);
        Assert.Equal(GoldfishOperation.CreateToken, action.Action);
        Assert.Equal(token == "construct" ? GoldfishScalingToken.Construct : GoldfishScalingToken.GnomeSoldier, action.Token);
    }

    [Theory]
    [InlineData("construct", "Construct", ".token")]
    [InlineData("construct", "treasure", ".token")]
    [InlineData(",\"token\":\"construct\"", "", ".token")]
    [InlineData("\"construct\"", "1", ".token")]
    [InlineData("\"construct\"", "\"construct\",\"count\":2", ".count")]
    [InlineData("\"enters\"", "\"continuous\"", ".action")]
    [InlineData("\"do\":[", "\"do\":[{\"action\":\"searchLibrary\",\"find\":{\"types\":[\"artifact\"]},\"to\":\"hand\"},", ".do")]
    [InlineData("\"construct\"}]", "\"construct\"},{\"action\":\"searchLibrary\",\"find\":{\"types\":[\"artifact\"]},\"to\":\"hand\"}]", ".do")]
    public void Load_InvalidToken_RejectsFile(string before, string after, string field)
    {
        var error = Assert.Throws<InvalidDataException>(() => Read(TokenRule.Replace(before, after)));
        Assert.Contains(field, error.Message);
    }

    [Theory]
    [InlineData("any", "1", "accept", 1)]
    [InlineData("firstNoncreatureEachTurn", "\"sourcePower\"", "required", 0)]
    [InlineData("firstNoncreatureEachTurn", "100", "decline", 100)]
    [InlineData("any", "\"sourcePower\"", "accept", 0)]
    public void Read_OpponentCastsSpell_PreservesPayment(string scope, string cost, string choice, int fixedCost)
    {
        var rule = ParseSingleRule(Payment.Replace("\"any\"", $"\"{scope}\"")
            .Replace("\"cost\":1", $"\"cost\":{cost}").Replace("required", choice));
        Assert.Equal(GoldfishRuleEvent.OpponentCastsSpell, rule.When);
        Assert.Equal(scope, rule.Scope);
        var action = Assert.Single(rule.Actions);
        Assert.Equal(GoldfishOperation.DrawUnlessPaid, action.Action);
        Assert.Equal(fixedCost, action.Count);
        Assert.Equal(fixedCost == 0, action.SourcePower);
        Assert.Equal(choice, action.Choice);
    }

    [Theory]
    [InlineData(",\"scope\":\"any\"", "", ".scope")]
    [InlineData("\"any\"", "1", ".scope")]
    [InlineData("\"any\"", "\"firstEachTurn\"", ".scope")]
    [InlineData("\"scope\":", "\"scope\":\"any\",\"scope\":", "duplicate field")]
    [InlineData("\"scope\":", "\"controller\":\"any\",\"scope\":", ".controller")]
    [InlineData("\"scope\":", "\"spell\":{},\"scope\":", ".spell")]
    [InlineData(",\"cost\":1", "", ".cost")]
    [InlineData("\"cost\":1", "\"cost\":1,\"cost\":\"sourcePower\"", "duplicate field")]
    [InlineData("\"cost\":1", "\"cost\":1,\"count\":1", ".count")]
    [InlineData(",\"choice\":\"required\"", "", ".choice")]
    [InlineData("\"required\"", "\"optional\"", ".choice")]
    [InlineData("\"required\"", "true", ".choice")]
    [InlineData("drawUnlessPaid", "gainLife", ".cost")]
    [InlineData("opponentCastsSpell", "otherCreatureEnters", ".action")]
    [InlineData("opponentCastsSpell", "enters", ".scope")]
    [InlineData("\"do\":[", "\"do\":[{\"action\":\"drawUnlessPaid\",\"cost\":1,\"choice\":\"required\"},", ".do")]
    public void Load_InvalidPayment_RejectsFile(string before, string after, string field)
    {
        var error = Assert.Throws<InvalidDataException>(() => Read(Payment.Replace(before, after)));
        Assert.Contains(field, error.Message);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("101")]
    [InlineData("1.5")]
    [InlineData("1.0")]
    [InlineData("1e0")]
    [InlineData("\"1\"")]
    [InlineData("\"SourcePower\"")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("[]")]
    [InlineData("{}")]
    public void Load_InvalidPaymentCost_RejectsFile(string cost)
    {
        var error = Assert.Throws<InvalidDataException>(() => Read(Payment.Replace("\"cost\":1", $"\"cost\":{cost}")));
        Assert.Contains("rules[0].do[0].cost", error.Message);
    }

    [Theory]
    [InlineData("any", "accept", 1)]
    [InlineData("opponent", "required", 100)]
    [InlineData("you", "decline", 5)]
    public void Read_OtherCreatureEnters_PreservesListener(string controller, string choice, int count)
    {
        string json = Listener.Replace("\"any\"", $"\"{controller}\"").Replace("accept", choice)
            .Replace("\"count\":1", $"\"count\":{count}");
        var rule = ParseSingleRule(json);
        Assert.Equal(GoldfishRuleEvent.OtherCreatureEnters, rule.When);
        Assert.Equal(controller, rule.Controller);
        var action = Assert.Single(rule.Actions);
        Assert.Equal(GoldfishOperation.GainLife, action.Action);
        Assert.Equal(count, action.Count);
        Assert.Equal(choice, action.Choice);
    }

    [Theory]
    [InlineData(",\"controller\":\"any\"", "", ".controller")]
    [InlineData("\"any\"", "\"self\"", ".controller")]
    [InlineData("\"controller\":", "\"controller\":\"you\",\"controller\":", "duplicate field")]
    [InlineData("\"controller\":", "\"spell\":{},\"controller\":", ".spell")]
    [InlineData(",\"choice\":\"accept\"", "", ".choice")]
    [InlineData("accept", "sometimes", ".choice")]
    [InlineData("\"choice\":", "\"choice\":\"decline\",\"choice\":", "duplicate field")]
    [InlineData("\"count\":1,", "", ".count")]
    [InlineData("\"count\":1", "\"count\":0", ".count")]
    [InlineData("\"count\":1", "\"count\":101", ".count")]
    [InlineData("\"count\":1", "\"count\":1.5", ".count")]
    [InlineData("\"count\":1", "\"count\":1,\"target\":\"you\"", ".target")]
    [InlineData("gainLife", "lookAtTop", ".action")]
    [InlineData("otherCreatureEnters", "enters", ".controller")]
    [InlineData("otherCreatureEnters", "castSpell", ".spell")]
    [InlineData("\"do\":[", "\"do\":[{\"action\":\"gainLife\",\"count\":1,\"choice\":\"accept\"},", ".do")]
    public void Load_InvalidListener_RejectsFile(string before, string after, string field)
    {
        var error = Assert.Throws<InvalidDataException>(() => Read(Listener.Replace(before, after)));
        Assert.Contains(field, error.Message);
    }

    [Theory]
    [InlineData("plains", "Land — Plains", "battlefieldTapped")]
    [InlineData("island", "Land — Island", "hand")]
    [InlineData("swamp", "Land — Swamp", "hand")]
    [InlineData("mountain", "Land — Mountain", "hand")]
    [InlineData("forest", "Land — Forest", "hand")]
    [InlineData("goblin", "Creature — Goblin Scout", "hand")]
    [InlineData("assembly-worker", "Artifact Creature — Assembly-Worker", "hand")]
    [InlineData("spacecraft", "Artifact — Spacecraft", "hand")]
    public void Profile_SubtypeSearch_MatchesPrintedSubtype(string subtype, string typeLine, string destination)
    {
        var rules = Read(FileText.Replace("\"types\"", "\"subtypes\"").Replace("artifact\"]", subtype + "\"]")
            .Replace("\"hand\"", $"\"{destination}\""));
        var card = Deck(rules, Entry()).Library[0];
        var filter = Assert.Single(Assert.Single(card.Rules).Actions).Find!;
        var target = Deck(rules, Entry("", typeLine, "Target")).Library[0];
        Assert.True(filter.Matches(target));
        Assert.False(filter.Matches(card));
    }

    [Fact]
    public void Load_MalformedSubtypeOrNonlandDestination_RejectsFile()
    {
        string text = FileText.Replace("\"types\"", "\"subtypes\"").Replace("artifact\"]", "spacecraft\"]");
        var error = Assert.Throws<InvalidDataException>(() => Read(text.Replace("spacecraft", "space craft")));
        Assert.Contains("rules[0].do[0].find.subtypes[0]", error.Message);
        Assert.Contains("subtype", error.Message);
        Assert.Throws<InvalidDataException>(() => Read(text.Replace("\"hand\"", "\"battlefieldTapped\"")));
    }

    [Fact]
    public void Describe_LocalSearchWithoutMatchingSubtype_WarnsWithoutBlocking()
    {
        var rules = Read(FileText.Replace("\"types\"", "\"subtypes\"").Replace("artifact\"]", "gobllin\"]"));
        var deck = Deck(rules, Entry());
        Assert.Contains(rules.Describe(deck), line => line.Contains("gobllin") && line.Contains("no match"));
    }

    [Fact]
    public void Load_ExcessiveBytesOrNesting_RejectsFile()
    {
        Assert.Throws<InvalidDataException>(() => Read(new string(' ', 65537) + FileText));
        Assert.Throws<InvalidDataException>(() => Read(new string('[', 17) + FileText + new string(']', 17)));
    }

    [Fact]
    public void Load_DuplicateCardsOrPartialReplacement_RejectsFile()
    {
        Assert.Throws<InvalidDataException>(() => Read(FileText.Replace("Scout", "The Seriema")));
        File.WriteAllText(Path.Combine(_folder.FullName, "duplicate.json"), FileText);
        Assert.Contains("duplicate card", Assert.Throws<InvalidDataException>(() => Read()).Message);
    }

    [Fact]
    public void Load_SameDataWithDifferentOrdering_HashAndBoundRuleSurviveLaterDisable()
    {
        var snapshot = Read();
        var reordered = Read(FileText.Replace("\"card\":\"Scout\", \"note\":\"Find an artifact.\"",
            "\"note\":\"Find an artifact.\", \"card\":\"Scout\""));
        Assert.Equal(snapshot.Hash, reordered.Hash);
        var disabled = Read("""{"card":"Scout","enabled":false}""");
        Assert.NotEqual(snapshot.Hash, disabled.Hash);
        snapshot.Validate([Entry()]);
        var deck = Deck(snapshot, Entry());
        Assert.Single(deck.Library[0].Rules);
        Assert.Contains(snapshot.Describe(deck), message => message.Contains(deck.Library[0].ComputeOracleHash()));
        Assert.Empty(Deck(disabled, Entry()).Library[0].Rules);
    }

    [Fact]
    public void Validate_AmbiguousOrAbsentIdentity_RejectsRule()
    {
        var rules = Read();
        Assert.Throws<InvalidDataException>(() => rules.Validate([]));
        Assert.Throws<InvalidDataException>(() => rules.Validate([Entry(name: "scout")]));
        Assert.Throws<InvalidDataException>(() => rules.Validate([Entry(), Entry(Other)]));
    }

    [Theory]
    [InlineData(Other, "Artifact")]
    [InlineData(Line + "\n" + Line, "Artifact")]
    [InlineData(Line, "Land")]
    [InlineData("Flying", "Creature")]
    [InlineData("Draw a card.", "Artifact")]
    public void Profile_StaleAmbiguousLandOrOwnedLine_RejectsRule(string text, string type)
    {
        var rules = Read(text is "Flying" or "Draw a card." ? FileText.Replace(Line, text) : FileText);
        Assert.Throws<InvalidDataException>(() => rules.Validate([Entry(text, type)]));
    }

    /// <summary>A local mana profile cannot replace a bundled artifact's printed abilities.</summary>
    [Fact]
    public void Load_ManaModesOnHarnessedStone_RejectsIncompleteReplacement()
    {
        var error = Assert.Throws<InvalidDataException>(() => Read("""
            { "card":"The Mind Stone", "note":"Check mana.",
              "manaModes":{ "safe":"colorless", "damage":1, "colors":["blue","white"] } }
            """));
        Assert.Contains("abilities", error.Message);
    }

    [Theory]
    [InlineData("Scout", "Creature", "")]
    [InlineData("Scout", "Artifact Land", "")]
    [InlineData("Battery", "Artifact", "{T}, Sacrifice this artifact: Add one mana of any color.")]
    public void Validate_ManaModesOnInvalidSource_RejectsDefinition(string name, string type, string oracle)
    {
        var rules = Read($$"""
            { "card":"{{name}}", "note":"Check mana.",
              "manaModes":{ "safe":"colorless", "damage":1, "colors":["blue","white"] } }
            """);
        var error = Assert.Throws<InvalidDataException>(() => rules.Validate([Entry(oracle, type, name)]));
        Assert.Contains("manaModes", error.Message);
    }

    [Fact]
    public void Load_OverrideDropsManaModes_RejectsPartialReplacement()
    {
        var error = Assert.Throws<InvalidDataException>(() => Read(FileText.Replace("Scout", "Talisman of Progress")));
        Assert.Contains("manaModes", error.Message);
    }

    [Theory]
    [InlineData("""{"safe":"colorless","damage":1,"colors":["red","red"]}""")]
    [InlineData("""{"safe":"colorless","damage":1,"colors":["blue","colorless"]}""")]
    [InlineData("""{"safe":"colorless","damage":0,"colors":["red","green"]}""")]
    [InlineData("""{"safe":"green","damage":1,"colors":["red","green"]}""")]
    [InlineData("""{"safe":"colorless","damage":1,"colors":[]}""")]
    public void Load_InvalidManaModes_RejectsDefinition(string modes)
    {
        var error = Assert.Throws<InvalidDataException>(() =>
            Read($$"""{"card":"Fixture","note":"Check mana.","manaModes":{{modes}} }"""));
        Assert.Contains("manaModes", error.Message);
    }

    [Theory]
    [InlineData("Lightning Greaves")]
    [InlineData("Swiftfoot Boots")]
    [InlineData("Gandalf the White")]
    [InlineData("High Fae Trickster")]
    [InlineData("Chimil, the Inner Sun")]
    [InlineData("Wizard Class")]
    [InlineData("Proft's Eidetic Memory")]
    [InlineData("The Ozolith")]
    [InlineData("Dreamtide Whale")]
    [InlineData("Harmonic Prodigy")]
    [InlineData("Veyran, Voice of Duality")]
    [InlineData("Ichormoon Gauntlet")]
    [InlineData("The Mind Stone")]
    public void Read_PartialOverride_RequiresEveryPrintedAbility(string name)
    {
        var error = Assert.Throws<InvalidDataException>(() => Read(FileText.Replace("Scout", name)));
        Assert.Contains("retain every printed ability", error.Message);
    }

    [Fact]
    public void Validate_PowerPaymentOnEnchantment_RejectsCost()
    {
        const string line = "Whenever an opponent casts a spell, draw a card unless that player pays {1}.";
        var rules = Read(Payment.Replace("\"cost\":1", "\"cost\":\"sourcePower\""));

        var error = Assert.Throws<InvalidDataException>(() => rules.Validate([Entry(line, "Enchantment")]));

        Assert.Contains("rules[0].do[0].cost", error.Message);
        Assert.Contains("requires a creature", error.Message);
    }

    [Fact]
    public void Apply_RhysticStudy_RejectsOverlappingReadingAndKeepsOtherLine()
    {
        const string name = "Rhystic Study";
        const string line = "Whenever an opponent casts a spell, you may draw a card unless that player pays {1}.";
        var deck = Deck(GoldfishCardRules.Default, Entry($"{line}\n{Other}", "Enchantment", name));
        var overlap = new GoldfishReading(name, line, GoldfishReadingOutcome.NoEffectThatMatters, []);
        var distinct = new GoldfishReading(name, Other, GoldfishReadingOutcome.NoEffectThatMatters, []);

        Assert.Throws<InvalidDataException>(() => GoldfishReadingApplicator.Apply(deck, new([overlap], [])));
        var applied = GoldfishReadingApplicator.Apply(deck, new([distinct], []));
        var card = applied.Deck.Library[0];

        Assert.Equal(distinct, Assert.Single(applied.AppliedReadings));
        Assert.Equal(line, Assert.Single(card.Rules).Line);
        Assert.Equal(GoldfishLineStatus.Read, card.Lines[0].Status);
        Assert.Null(GoldfishPlayer.ModelFor(name));
        Assert.Contains("table only", Assert.Single(GoldfishCardRules.Default.Describe(applied.Deck)));
    }

    [Fact]
    public void Validate_LocalRuleOnTappedEntry_RejectsNativeLine()
    {
        const string line = "Creatures your opponents control enter tapped.";
        var rules = Read(FileText.Replace(Line, line));

        var error = Assert.Throws<InvalidDataException>(() => rules.Validate([Entry(line, "Enchantment")]));

        Assert.Contains("rules[0].line", error.Message);
        Assert.Contains("native", error.Message);
    }

    [Fact]
    public void Apply_Authority_SeparatesReplacementFromOwnedGain()
    {
        const string name = "Authority of the Consuls";
        const string replacement = "Creatures your opponents control enter tapped.";
        const string gain = "Whenever a creature an opponent controls enters, you gain 1 life.";
        var deck = Deck(GoldfishCardRules.Default, Entry($"{replacement}\n{gain}\n{Other}", "Enchantment", name));
        static GoldfishReading Reading(string line) =>
            new(name, line, GoldfishReadingOutcome.NoEffectThatMatters, []);
        var stale = Reading(replacement);
        var other = Reading(Other);

        var applied = GoldfishReadingApplicator.Apply(deck, new([stale, other], []));
        var card = applied.Deck.Library[0];

        Assert.Contains("native", Assert.Single(applied.Warnings));
        Assert.Equal(other, Assert.Single(applied.AppliedReadings));
        Assert.True(card.TapsOpposingCreatures);
        Assert.Equal(gain, Assert.Single(card.Rules).Line);
        Assert.Equal(GoldfishLineStatus.Read, card.Lines[0].Status);
        Assert.Equal(GoldfishLineStatus.Read, card.Lines[1].Status);
        Assert.Throws<InvalidDataException>(() =>
            GoldfishReadingApplicator.Apply(deck, new([Reading(gain)], [])));
    }

    [Fact]
    public void Validate_LocalRuleOnTransmute_RejectsNativeLine()
    {
        var rules = Read(FileText.Replace(Line, Transmute));
        var error = Assert.Throws<InvalidDataException>(() => rules.Validate([Entry(Transmute)]));
        Assert.Contains("rules[0].line", error.Message);
        Assert.Contains("native", error.Message);
    }

    [Fact]
    public void Profile_DisjointLocalRule_PreservesTransmuteAndBothNotes()
    {
        var card = Deck(Read(), Entry(Line + "\n" + Transmute)).Library[0];

        Assert.Single(card.Rules);
        Assert.NotNull(card.TransmuteCost);
        Assert.Equal(1, card.TransmuteLineIndex);
        Assert.All(card.Lines, line => Assert.Equal(GoldfishLineStatus.Read, line.Status));
        Assert.Contains("Transmute", card.SimulationNote);
        Assert.Contains("Find an artifact.", card.SimulationNote);
    }

    [Fact]
    public void Apply_PreviouslyUnreadTransmute_SkipsOverlapAndAppliesDisjointNoEffect()
    {
        var deck = Deck(GoldfishCardRules.Default, Entry(Transmute + "\n" + Other));
        var old = new GoldfishReading("Scout", Transmute + " (Discard this card.)", GoldfishReadingOutcome.Effects,
            [new(GoldfishCard.EffectKind.Draw, GoldfishCard.Trigger.Resolution, 1)]);
        var other = new GoldfishReading("Scout", Other, GoldfishReadingOutcome.NoEffectThatMatters, []);

        var applied = GoldfishReadingApplicator.Apply(deck, new([old, other], []));
        var card = applied.Deck.Library[0];

        Assert.Equal(other, Assert.Single(applied.AcceptedReadings));
        Assert.Equal(other, Assert.Single(applied.AppliedReadings));
        Assert.Contains("native", Assert.Single(applied.Warnings));
        Assert.Empty(card.Effects);
        Assert.True(card.IsModelled);
        Assert.NotNull(card.TransmuteCost);
        Assert.Equal(GoldfishLineStatus.Read, card.Lines[0].Status);
        Assert.Equal(GoldfishLineStatus.AiRead, card.Lines[1].Status);
    }

    [Fact]
    public void Apply_DisjointDrawReading_RestoresRemovalBaselineWithTransmuteRead()
    {
        const string mode = "• Target player draws two cards.";
        const string text = "Choose one —\n" + mode + "\n• Return target creature to its owner's hand.\n" + Transmute;
        var deck = Deck(GoldfishCardRules.Default, Entry(text, "Instant"));
        Assert.NotNull(deck.Library[0].WithoutNewRemoval);
        var draw = new GoldfishReading("Scout", mode, GoldfishReadingOutcome.Effects,
            [new(GoldfishCard.EffectKind.Draw, GoldfishCard.Trigger.Resolution, 2)]);

        var applied = GoldfishReadingApplicator.Apply(deck, new([draw], []));
        var card = applied.Deck.Library[0];

        Assert.Single(applied.AppliedReadings);
        Assert.Null(card.WithoutNewRemoval);
        Assert.False(card.IsTargetedRemoval);
        Assert.NotNull(card.TransmuteCost);
        Assert.Equal(GoldfishLineStatus.Read, card.Lines[^1].Status);
    }

    [Fact]
    public void Apply_DisjointNoEffectReading_PreservesRuleAndPlayability()
    {
        var rules = Read();
        var deck = Deck(rules, Entry(Line + "\n" + Other));
        static GoldfishReadingResult Reading(string line) =>
            new([new GoldfishReading("Scout", line, GoldfishReadingOutcome.NoEffectThatMatters, [])], []);

        Assert.Throws<InvalidDataException>(() => GoldfishReadingApplicator.Apply(deck, Reading(Line)));
        var applied = GoldfishReadingApplicator.Apply(deck, Reading(Other));
        var card = applied.Deck.Library[0];
        Assert.Single(applied.AppliedReadings);
        Assert.Same(rules, applied.Deck.CardRules);
        Assert.Single(card.Rules);
        Assert.True(card.IsModelled);
        Assert.Equal("Find an artifact.", card.SimulationNote);
        Assert.Equal(GoldfishLineStatus.Read, card.Lines[0].Status);
        Assert.Equal(GoldfishLineStatus.AiRead, card.Lines[1].Status);
    }
}
