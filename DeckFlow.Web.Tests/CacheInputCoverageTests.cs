using System.Reflection;
using DeckFlow.Core.Analysis.Comparison;
using DeckFlow.Core.Analysis.Packets;
using Xunit;

namespace DeckFlow.Web.Tests;

/// <summary>Guards the classification of request properties for packet cache keys.</summary>
public sealed class CacheInputCoverageTests
{
    /// <summary>Requires every analysis request property to have a cache input or a documented exclusion.</summary>
    [Fact]
    public void DeckAnalysisRequest_PropertiesAreClassifiedForCacheKey()
    {
        var renamedInputs = new Dictionary<string, string>
        {
            [nameof(DeckAnalysisRequest.TargetAiPlatform)] = nameof(DeckAnalysisCacheInputs.TargetAiPlatformKey),
            [nameof(DeckAnalysisRequest.SelectedAnalysisQuestions)] = nameof(DeckAnalysisCacheInputs.SelectedQuestionIds)
        };
        string[] excludedProperties =
        [
            // Why: The input mode selects DeckSource, which is keyed along with the canonical deck text.
            nameof(DeckAnalysisRequest.DeckInputSource),
            // Why: The URL is keyed through DeckSource and the canonical deck text loaded from it.
            nameof(DeckAnalysisRequest.DeckUrl),
            // Why: Pasted text is keyed through DeckSource and its canonical deck text.
            nameof(DeckAnalysisRequest.DeckText),
            // Why: The saved score is restored only on an early return that never writes a cache entry.
            nameof(DeckAnalysisRequest.ScoreJson),
            // Why: The saved audit is restored only on an early return that never writes a cache entry.
            nameof(DeckAnalysisRequest.InteractionAuditJson),
            // Why: The saved win-condition map is restored only on an early return that never writes a cache entry.
            nameof(DeckAnalysisRequest.WinConMapJson),
            // Why: The analysis build does not read the submitted ruleset ID.
            nameof(DeckAnalysisRequest.CommanderRulesetId)
        ];

        AssertCacheInputsCoverRequest<DeckAnalysisRequest, DeckAnalysisCacheInputs>(renamedInputs, excludedProperties);
    }

    /// <summary>Requires every comparison request property to have a cache input or a documented exclusion.</summary>
    [Fact]
    public void DeckComparisonRequest_PropertiesAreClassifiedForCacheKey()
    {
        var renamedInputs = new Dictionary<string, string>
        {
            [nameof(DeckComparisonRequest.DeckASource)] = nameof(DeckComparisonCacheInputs.NormalizedDeckASource),
            [nameof(DeckComparisonRequest.DeckBSource)] = nameof(DeckComparisonCacheInputs.NormalizedDeckBSource),
            [nameof(DeckComparisonRequest.TargetAiPlatform)] = nameof(DeckComparisonCacheInputs.TargetAiPlatformKey)
        };
        string[] excludedProperties =
        [
            // Why: The input mode selects DeckASource, which is keyed through the canonical deck text.
            nameof(DeckComparisonRequest.DeckAInputSource),
            // Why: The URL is keyed through the canonical deck text loaded from DeckASource.
            nameof(DeckComparisonRequest.DeckAUrl),
            // Why: Pasted text is keyed through the canonical deck text from DeckASource.
            nameof(DeckComparisonRequest.DeckAText),
            // Why: The input mode selects DeckBSource, which is keyed through the canonical deck text.
            nameof(DeckComparisonRequest.DeckBInputSource),
            // Why: The URL is keyed through the canonical deck text loaded from DeckBSource.
            nameof(DeckComparisonRequest.DeckBUrl),
            // Why: Pasted text is keyed through the canonical deck text from DeckBSource.
            nameof(DeckComparisonRequest.DeckBText),
            // Why: The comparison build does not read the submitted ruleset ID.
            nameof(DeckComparisonRequest.CommanderRulesetId),
            // Why: A cache hit replays packet artifacts without the parsed comparison response.
            nameof(DeckComparisonRequest.ComparisonResponseJson)
        ];

        AssertCacheInputsCoverRequest<DeckComparisonRequest, DeckComparisonCacheInputs>(renamedInputs, excludedProperties);
    }

    private static void AssertCacheInputsCoverRequest<TRequest, TCacheInputs>(
        Dictionary<string, string> renamedInputs,
        string[] excludedProperties)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        var inputNames = typeof(TCacheInputs).GetProperties(flags).Select(property => property.Name).ToHashSet();
        var unclassified = typeof(TRequest).GetProperties(flags)
            .Select(property => property.Name)
            .Where(name => !excludedProperties.Contains(name) && !inputNames.Contains(renamedInputs.GetValueOrDefault(name, name)))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.True(unclassified.Length == 0,
            $"Unclassified {typeof(TRequest).Name} cache-key properties: {string.Join(", ", unclassified)}");
    }
}
