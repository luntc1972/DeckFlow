using DeckFlow.Core.Integration.Scryfall;
using Xunit;
using Fixture = DeckFlow.Core.Tests.AgentTools.GoldfishToolTests.Fixture;

namespace DeckFlow.Core.Tests.AgentTools;

/// <summary>Shared card and saved reading for the swap-test fixtures.</summary>
internal static class SwapTestFixtureData
{
    internal static readonly ScryfallCard Candidate = new(
        "Candidate Rock", "{1}", "Artifact", "{T}: Add {C}.", null, null, [], [], null, null, null,
        ProducedMana: ["C"], Legalities: new Dictionary<string, string> { ["commander"] = "legal" });

    internal static async Task SaveApproximateReadingAsync(Fixture fixture, string line)
    {
        string path = Path.Combine(fixture.DataDirectory, "import.json");
        await File.WriteAllTextAsync(path, $"[{GoldfishToolTests.ApproximateReading(line)}]");
        Assert.Equal(0, await fixture.InvokeAsync($"--bracket 3 --ai-cards \"{path}\""));
        Assert.True(File.Exists(fixture.SavedPath));
    }
}
