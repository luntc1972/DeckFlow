using DeckFlow.Core.Commander;

namespace DeckFlow.Core.Tests.Commander;

public sealed class CommanderDeckFactsTests
{
    [Fact]
    public void CountPermanentFastManaGameChangers_MixedCategories_CountsOnlyPermanentFastMana()
    {
        var facts = CommanderDeckFacts.Create(
            ["Mana Vault", "Chrome Mox", "Demonic Tutor"],
            CommanderRuleset.LoadEmbedded(),
            CommanderComboEvidence.CheckedNone);

        Assert.Equal(2, facts.CountPermanentFastManaGameChangers());
    }

    [Fact]
    public void CountPermanentFastManaGameChangers_OnlyTutorGameChanger_ReturnsZero()
    {
        var facts = CommanderDeckFacts.Create(
            ["Demonic Tutor"],
            CommanderRuleset.LoadEmbedded(),
            CommanderComboEvidence.CheckedNone);

        Assert.Equal(0, facts.CountPermanentFastManaGameChangers());
    }
}
