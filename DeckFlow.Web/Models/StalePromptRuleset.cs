namespace DeckFlow.Web.Models;

/// <summary>
/// Identifies a restored prompt that predates rulesets or uses a different Commander ruleset.
/// </summary>
/// <param name="StoredRulesetId">The archived ruleset ID, or null for a legacy archive.</param>
/// <param name="CurrentRulesetId">The active ruleset ID.</param>
public sealed record StalePromptRuleset(string? StoredRulesetId, string CurrentRulesetId)
{
    /// <summary>
    /// Gets the banner text identifying the rulesets and explaining how to enable copying.
    /// </summary>
    public string Message => (StoredRulesetId is null
        ? "The uploaded prompt predates rulesets."
        : $"The uploaded prompt uses ruleset {StoredRulesetId}.")
        + $" The current ruleset is {CurrentRulesetId}. Regenerate before copying the prompt.";

    /// <summary>
    /// Returns a ruleset mismatch only when at least one restored prompt output contains text.
    /// </summary>
    public static StalePromptRuleset? DetectForStoredPrompts(
        string? storedRulesetId,
        string currentRulesetId,
        params string?[] promptOutputs)
        => promptOutputs.Any(output => !string.IsNullOrWhiteSpace(output))
            ? Detect(storedRulesetId, currentRulesetId)
            : null;

    /// <summary>
    /// Returns a mismatch for an absent or different stored ruleset ID.
    /// </summary>
    public static StalePromptRuleset? Detect(string? storedRulesetId, string currentRulesetId)
    {
        if (string.IsNullOrWhiteSpace(storedRulesetId))
        {
            return new StalePromptRuleset(null, currentRulesetId);
        }

        return string.Equals(storedRulesetId, currentRulesetId, StringComparison.Ordinal)
            ? null
            : new StalePromptRuleset(storedRulesetId, currentRulesetId);
    }
}
