using DeckFlow.Core.Commander;

namespace DeckFlow.Core.Tests.Commander;

public sealed class CommanderConstraintCodeExtensionsTests
{
    [Theory]
    [InlineData(CommanderConstraintCode.GameChangerTotal, "Game Changer count")]
    [InlineData(CommanderConstraintCode.GameChangerCategoryCap, "Permanent Fast Mana")]
    [InlineData(CommanderConstraintCode.TwoCardCombo, "two-card win combos")]
    [InlineData(CommanderConstraintCode.MassLandDenial, "mass land denial")]
    [InlineData(CommanderConstraintCode.DeclaredExtraTurns, "declared multi-extra-turn plan")]
    public void ToLabel_DefinedCode_ReturnsExpectedLabel(CommanderConstraintCode code, string expectedLabel)
    {
        Assert.Equal(expectedLabel, code.ToLabel());
    }

    [Fact]
    public void ToLabel_UndefinedCode_ReturnsCodeString()
    {
        const CommanderConstraintCode code = (CommanderConstraintCode)int.MaxValue;

        Assert.Equal(code.ToString(), code.ToLabel());
    }
}
