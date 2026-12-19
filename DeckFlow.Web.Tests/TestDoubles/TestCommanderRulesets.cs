using System.Text.Json;
using DeckFlow.Core.Commander;

namespace DeckFlow.Web.Tests.TestDoubles;

internal static class TestCommanderRulesets
{
    internal static CommanderBanRuleset Load(string rulesetId, string[]? namedBans = null,
        string[]? companionOnly = null, string[]? unbanOverrides = null)
    {
        using var stream = new MemoryStream(CreateBanJson(rulesetId, namedBans, companionOnly, unbanOverrides));
        return CommanderBanRuleset.Load(stream);
    }

    internal static byte[] CreateBanJson(string rulesetId, string[]? namedBans = null,
        string[]? companionOnly = null, string[]? unbanOverrides = null)
    {
        const string effectiveDate = "2026-12-14";
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            rulesetId,
            effectiveDate,
            sourceLinks = new[] { "https://example.com/commander" },
            namedBans = namedBans ?? [],
            companionOnly = companionOnly ?? [],
            unbanOverrides = (unbanOverrides ?? []).Select(name => new { name, effectiveDate }).ToArray(),
        });
    }
}
