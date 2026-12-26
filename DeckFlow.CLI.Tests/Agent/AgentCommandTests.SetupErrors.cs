using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.CLI.Agent;
using DeckFlow.Core.Agent;
using DeckFlow.Core.Tests.Agent.Fixtures;
using Xunit;

namespace DeckFlow.Core.Tests.Agent;

public sealed partial class AgentCommandTests
{
    private const string SetupErrorValue = "private-setup-error-value";

    [Theory]
    [InlineData("""{"observations":10,"proposals":10,"acceptedRevisions":6,"duration":"private-setup-error-value"}""",
        " at duration", "durationMinutes")]
    [InlineData("""{"observations":10,"proposals":10}""", "", "acceptedRevisions, durationMinutes")]
    public async Task Init_MalformedBudget_ReportsMissingRootFields(string input, string location, string missing)
    {
        using var run = new Fixture();
        var budget = run.WriteFile("bad-budget.json", input);

        var message = AssertSetupError(await run.InvokeAsync("", "init", run.SpecPath, budget), "init", run.Root);
        Assert.StartsWith($"Invalid budget file{location} on line 1:", message);
        Assert.EndsWith($"Missing required root fields: {missing}.", message);
    }

    [Theory]
    [InlineData("root")]
    [InlineData("deck")]
    [InlineData("catalog")]
    public async Task Init_UnknownRunSpecField_ReportsPlace(string container)
    {
        using var run = new Fixture();
        var spec = JsonNode.Parse(File.ReadAllText(run.SpecPath))!.AsObject();
        var catalog = spec["canonicalCards"]!.AsObject().First();
        var (target, place) = container switch
        {
            "deck" => (spec["initialDeck"]![0]!.AsObject(), "initialDeck[0]."),
            "catalog" => (catalog.Value!.AsObject(), $"canonicalCards.{catalog.Key}."),
            _ => (spec, "")
        };
        target["extra"] = SetupErrorValue;
        var path = run.WriteFile("bad-spec.json", spec.ToJsonString());

        var message = AssertSetupError(await run.InvokeAsync("", "init", path, run.BudgetPath), "init", run.Root);
        Assert.StartsWith($"Invalid run spec at {place}extra on line 1:", message);
    }

    [Theory]
    [InlineData("wrong type", "initialDeck[0].quantity")]
    [InlineData("unknown enum", "mode")]
    [InlineData("null", "initialDeck")]
    [InlineData("repeated", "schemaVersion")]
    [InlineData("missing nested name", "canonicalCards")]
    public async Task Init_RunSpecSchemaError_ReportsPlaceAndFieldWording(string fault, string place)
    {
        using var run = new Fixture();
        var spec = JsonNode.Parse(File.ReadAllText(run.SpecPath))!.AsObject();
        var repeated = "";
        switch (fault)
        {
            case "wrong type":
                spec["initialDeck"]![0]!["quantity"] = SetupErrorValue;
                break;
            case "unknown enum":
                spec["mode"] = SetupErrorValue;
                break;
            case "null":
                spec["initialDeck"] = null;
                break;
            case "repeated":
                repeated = "\"schemaVersion\":1,";
                break;
            case "missing nested name":
                var catalog = spec["canonicalCards"]!.AsObject().First();
                catalog.Value!.AsObject().Remove("name");
                place += "." + catalog.Key;
                break;
        }

        var input = spec.ToJsonString().Insert(1, repeated);
        var path = run.WriteFile("bad-spec.json", input);

        var message = AssertSetupError(await run.InvokeAsync("", "init", path, run.BudgetPath), "init", run.Root);
        Assert.StartsWith($"Invalid run spec at {place} on line 1:", message);
        Assert.EndsWith("a field is unknown, missing, repeated or has the wrong kind of value.", message);
        Assert.DoesNotContain("not valid JSON", message);
    }

    [Fact]
    public async Task Preview_MalformedChangeSet_ReportsSameErrorFromStdinAndFile()
    {
        using var run = new Fixture();
        await run.InitAsync();
        run.EnvironmentOverrides["DECKFLOW_AGENT_INPUT_DIR"] = run.Root;
        var changes = JsonNode.Parse(Change(run.InitialId, removes: [Card(Cut)]))!.AsObject();
        changes["removes"]![0]!["quantity"] = SetupErrorValue;
        var input = changes.ToJsonString();
        run.WriteFile("bad-changes.json", input);

        var stdin = AssertSetupError(await run.InvokeAsync(input, "preview", run.RunId), "preview", run.Root);
        var file = AssertSetupError(await run.InvokeAsync("", "preview", run.RunId, "--input", "bad-changes.json"),
            "preview", run.Root);
        Assert.StartsWith("Invalid change set at removes[0].quantity on line 1:", stdin);
        Assert.Equal(stdin, file);
    }

    [Theory]
    [InlineData("{\n\"schemaVersion\":1,}", "on line 2")]
    [InlineData("", "on line 1")]
    [InlineData("""{"initialDeck":[{"cardId":"00000000-0000-0000-0000-000000000001","quantity":1,"zone":"MainDeck"},]}""",
        "at initialDeck")]
    public async Task Init_InvalidRunSpecJson_ReportsSyntaxError(string input, string location)
    {
        using var run = new Fixture();
        var path = run.WriteFile("bad-spec.json", input);

        var message = AssertSetupError(await run.InvokeAsync("", "init", path, run.BudgetPath), "init", run.Root);
        Assert.StartsWith("Invalid run spec", message);
        Assert.Contains(location, message);
        Assert.EndsWith("not valid JSON.", message);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"private-setup-error-value\"")]
    [InlineData("null")]
    public async Task Init_NonObjectRunSpec_RequiresJsonObject(string input)
    {
        using var run = new Fixture();
        var path = run.WriteFile("bad-spec.json", input);

        var message = AssertSetupError(await run.InvokeAsync("", "init", path, run.BudgetPath), "init", run.Root);
        Assert.StartsWith("Invalid run spec", message);
        Assert.EndsWith("a JSON object is required.", message);
        Assert.DoesNotContain("field", message);
    }

    [Theory]
    [InlineData(false, "run spec")]
    [InlineData(true, "budget file")]
    public async Task Init_InputOverCap_NamesInput(bool budget, string inputName)
    {
        using var run = new Fixture();
        var input = File.ReadAllText(budget ? run.BudgetPath : run.SpecPath).PadRight(256 * 1024 + 1);
        var path = run.WriteFile("oversized.json", input);

        var result = await run.InvokeAsync("", "init", budget ? run.SpecPath : path, budget ? path : run.BudgetPath);
        Assert.Equal($"The {inputName} exceeds 256 KiB.", AssertSetupError(result, "init", run.Root));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Preview_StdinOverByteCap_NamesChangeSet(bool multibyte)
    {
        using var run = new Fixture();
        await run.InitAsync();
        var input = multibyte
            ? Change(run.InitialId, rationale: SetupErrorValue)
                .Replace(SetupErrorValue, new string('é', 140_000), StringComparison.Ordinal)
            : Change(run.InitialId).PadRight(256 * 1024 + 1);
        if (multibyte)
        {
            Assert.True(input.Length < 256 * 1024);
            Assert.True(System.Text.Encoding.UTF8.GetByteCount(input) > 256 * 1024);
        }

        var result = await run.InvokeAsync(input, "preview", run.RunId);
        Assert.Equal("The change set exceeds 256 KiB.", AssertSetupError(result, "preview", run.Root));
    }

    [Fact]
    public async Task Init_LongOrControlCharacterPath_SanitizesPlace()
    {
        using var run = new Fixture();
        var longName = new string('a', 121);
        var longPath = run.WriteFile("long-field.json", JsonSerializer.Serialize(new Dictionary<string, string>
        {
            [longName] = SetupErrorValue
        }));
        var controlPath = run.WriteFile("control-field.json", """{"bad\u0001field":"private-setup-error-value"}""");

        var truncated = AssertSetupError(await run.InvokeAsync("", "init", longPath, run.BudgetPath), "init", run.Root);
        Assert.StartsWith($"Invalid run spec at {new string('a', 117)}... on line 1:", truncated);
        var sanitized = AssertSetupError(await run.InvokeAsync("", "init", controlPath, run.BudgetPath), "init", run.Root);
        Assert.Contains("bad?field", sanitized);
        Assert.DoesNotContain("\u0001", sanitized, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Init_MalformedBudget_DoesNotExposeTypeNamePathOrInputValue()
    {
        using var run = new Fixture();
        var input = File.ReadAllText(run.BudgetPath)
            .Replace("\"durationMinutes\":20", $"\"durationMinutes\":\"{SetupErrorValue}\"", StringComparison.Ordinal);
        var path = run.WriteFile("private-budget.json", input);

        var result = await run.InvokeAsync("", "init", run.SpecPath, path);
        var message = AssertSetupError(result, "init", run.Root);
        Assert.DoesNotContain("private-budget.json", message);
    }

    [Fact]
    public async Task Import_UnknownFields_KeepDeckAndAuthorizationErrors()
    {
        using var run = new AgentAnalyzeCommandFixture();
        var deck = AgentAnalyzeCommandFixture.DeckJson();
        var unknownField = $"\"extra\":\"{SetupErrorValue}\",";
        var import = await run.ImportAsync(deck.Insert(1, unknownField));
        AssertLegacySetupError(new CommandResult(import.Code, import.Output), "import",
            AgentErrorCode.InvalidRunInput, "Import requires typed deck JSON with schema version 1, names, and positive quantities.");

        var authorization = run.Authorize(deck);
        var authPath = run.WriteFile("bad-authorization.json", File.ReadAllText(authorization).Insert(1, unknownField));
        var authorizedImport = await run.ImportAsync(deck, authPath);
        AssertLegacySetupError(new CommandResult(authorizedImport.Code, authorizedImport.Output), "import",
            AgentErrorCode.ImportNotAuthorized, "Import requires user authorization for this run and stdin content.");
    }

    [Fact]
    public async Task Rollback_UnknownAuthorizationField_KeepsAuthorizationError()
    {
        using var run = new Fixture();
        await run.InitAsync();
        var preview = await run.PreviewCutAsync();
        AssertOk(await run.InvokeAsync("", "apply", run.RunId, preview), "apply");
        var before = run.State;
        var authorization = run.Authorization(before.RunId, run.InitialId);
        var path = run.WriteFile("bad-authorization.json",
            File.ReadAllText(authorization).Insert(1, $"\"extra\":\"{SetupErrorValue}\","));

        var result = await run.InvokeAsync("", "rollback", run.RunId, before.CurrentRevisionId.ToString("D"),
            run.InitialId.ToString("D"), "--authorization", path);
        AssertLegacySetupError(result, "rollback", AgentErrorCode.UserAuthorizationRequired,
            "The rollback authorization file could not be read or parsed.");
    }

    private static string AssertSetupError(CommandResult result, string command, string root)
    {
        AssertError(result, command, "MalformedInput", AgentCommandExitCodes.MalformedInput);
        Assert.Equal(JsonValueKind.Null, result.Json.GetProperty("data").ValueKind);
        var reply = result.Json.GetRawText();
        Assert.DoesNotContain("System.", reply);
        Assert.DoesNotContain("DeckFlow.", reply);
        Assert.DoesNotContain(JsonEncodedText.Encode(root).ToString(), reply);
        Assert.DoesNotContain(SetupErrorValue, reply);
        return Text(result.Json.GetProperty("error"), "message");
    }

    private static void AssertLegacySetupError(CommandResult result, string command, AgentErrorCode code, string message)
    {
        AssertError(result, command, code.ToString(), AgentCommandExitCodes.Rejected);
        Assert.Equal(message, Text(result.Json.GetProperty("error"), "message"));
    }
}
