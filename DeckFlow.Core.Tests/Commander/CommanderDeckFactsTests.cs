using DeckFlow.Core.Commander;

namespace DeckFlow.Core.Tests.Commander;

public sealed class CommanderDeckFactsTests
{
    [Theory]
    [InlineData(new[] { "Mana Vault", "Chrome Mox", "Demonic Tutor" }, 2)]
    [InlineData(new[] { "Demonic Tutor" }, 0)]
    public void CountPermanentFastManaGameChangers_GameChangerMix_CountsOnlyPermanentFastMana(
        string[] cardNames, int expectedCount)
    {
        var facts = CommanderDeckFacts.Create(
            cardNames,
            CommanderRuleset.LoadEmbedded(),
            CommanderComboEvidence.CheckedNone);

        Assert.Equal(expectedCount, facts.CountPermanentFastManaGameChangers());
    }
}
