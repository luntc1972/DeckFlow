using DeckFlow.Core.Models;
using DeckFlow.Web.Models;
using Xunit;
using DeckFlow.Core.Analysis.Primer;

namespace DeckFlow.Web.Tests;

/// <summary>
/// Unit tests for <see cref="DeckPrimerRequest"/> setter normalization and null guards.
/// </summary>
public sealed class DeckPrimerRequestTests
{
    [Fact]
    public void PrimerStyle_DefaultsToStandard()
    {
        var request = new DeckPrimerRequest();

        Assert.Equal(PrimerOutputStyle.Standard, request.PrimerStyle);
    }

    [Fact]
    public void PrimerStyle_RoundTripsWhenSet()
    {
        var request = new DeckPrimerRequest
        {
            PrimerStyle = PrimerOutputStyle.MoxfieldRich
        };

        Assert.Equal(PrimerOutputStyle.MoxfieldRich, request.PrimerStyle);
    }

    [Fact]
    public void TargetAiPlatform_Setter_NormalizesUnknownToDefault()
    {
        var request = new DeckPrimerRequest
        {
            TargetAiPlatform = "bogus"
        };

        Assert.Equal(AiPlatform.Default.Key, request.TargetAiPlatform);
    }

    [Fact]
    public void SelectedSectionIds_NullSet_BecomesEmptyList()
    {
        var request = new DeckPrimerRequest();

        request.SelectedSectionIds = null!;

        Assert.NotNull(request.SelectedSectionIds);
        Assert.Empty(request.SelectedSectionIds);
    }
}
