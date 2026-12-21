namespace DeckFlow.Core.Content;

/// <summary>
/// Pure gpt-4o-mini token pricing shared by Core distillation validation and the KB orchestrator.
/// </summary>
public static class LlmTokenPricing
{
    // Why: gpt-4o-mini pricing confirmed 2026-05-27 per platform.openai.com (A1).
    private const decimal Gpt4oMiniInputUsdPerMillion = 0.15m;
    private const decimal Gpt4oMiniOutputUsdPerMillion = 0.60m;
    private const decimal TokensPerMillion = 1_000_000m;

    /// <summary>
    /// Computes the exact USD cost for billed gpt-4o-mini token usage.
    /// </summary>
    /// <param name="inputTokens">Exact input token count from the completion usage payload.</param>
    /// <param name="outputTokens">Exact output token count from the completion usage payload.</param>
    /// <returns>USD cost for the exact token counts.</returns>
    public static decimal ComputeCostUsd(int inputTokens, int outputTokens)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(inputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(outputTokens);

        return inputTokens / TokensPerMillion * Gpt4oMiniInputUsdPerMillion
            + outputTokens / TokensPerMillion * Gpt4oMiniOutputUsdPerMillion;
    }
}
