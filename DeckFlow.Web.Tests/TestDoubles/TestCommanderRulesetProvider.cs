using System.Text.Json;
using System.Text.Json.Nodes;
using DeckFlow.Core.Commander;

namespace DeckFlow.Web.Tests.TestDoubles;

internal sealed class TestCommanderRulesetProvider(CommanderRuleset ruleset) : ICommanderRulesetProvider
{
    public CommanderRuleset Ruleset { get; } = ruleset;

    internal static TestCommanderRulesetProvider LoadWithBanJson(byte[] banJson)
    {
        using var resource = typeof(CommanderRuleset).Assembly.GetManifestResourceStream("DeckFlow.Core.Commander.Ruleset.json")!;
        var snapshot = JsonNode.Parse(resource)!.AsObject();
        using var bans = new MemoryStream(banJson);
        foreach (var (name, value) in JsonNode.Parse(bans)!.AsObject())
        {
            snapshot[name] = value?.DeepClone();
        }

        using var stream = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(snapshot));
        return new TestCommanderRulesetProvider(CommanderRuleset.Load(stream));
    }
}
