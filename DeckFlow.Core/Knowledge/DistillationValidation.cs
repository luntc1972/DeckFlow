using System.Text;
using System.Text.RegularExpressions;
using DeckFlow.Core.Content;
using DeckFlow.Core.Knowledge.StatedRulesExtraction;

namespace DeckFlow.Core.Knowledge;

/// <summary>
/// Shared distillation output contracts and validators used by both the OpenAI and CLI-backed
/// distillation services to share summary, clip, principle, and vocabulary limits.
/// </summary>
internal static class DistillationValidation
{
    // Why: 60s is the conservative YouTube Shorts cutoff - long enough to exclude Shorts,
    // short enough to keep legitimate brief MTG videos.
    internal static readonly TimeSpan ShortVideoMaxDuration = TimeSpan.FromSeconds(60);
    internal const int SummaryMaxOutputTokens = 900;
    internal const int PrinciplesMaxOutputTokens = 6000;
    internal const int ClipsMaxOutputTokens = 2400;
    internal const int TagsMaxOutputTokens = 200;
    internal const int CombinedMaxOutputTokens =
        SummaryMaxOutputTokens + PrinciplesMaxOutputTokens + ClipsMaxOutputTokens + TagsMaxOutputTokens;
    internal const int SummaryMaxWords = 400;
    private const int MaxPrincipleCount = 20;
    private const int MaxPrincipleBodyWords = 150;
    internal const int MaxQuotedWordsPerExcerpt = 25;
    internal const int MinClipCount = 3;
    internal const int MaxClipCount = 15;
    internal const int MaxStatedRulesPerVideo = 40;
    internal const int MaxTranscriptInputTokens = 120_000;
    internal const int DistillationCallCount = 1;
    internal const string DistillStatusDistilled = "distilled";
    internal const string DistillStatusSkippedOverCap = "skipped_over_cap";
    internal const string DistillStatusFailed = "failed";
    internal const string DistillStatusFiltered = "filtered";

    // Why: Titles and abbreviations can precede capitalized words inside a sentence.
    private static readonly HashSet<string> SummaryTitleAbbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "Mr.", "Mrs.", "Ms.", "Dr.", "St.", "Jr.", "Sr.", "Prof.", "vs.", "Mt.", "Lt.", "Sgt.", "Gen.", "Col.", "Capt."
    };

    internal static string? NormalizeReason(string? reason, int maxLength = int.MaxValue)
    {
        if (reason is null)
        {
            return null;
        }

        // Why: PostgreSQL TEXT rejects NUL, and diagnostic text must never block a status write.
        var normalized = new StringBuilder(reason.Length);
        var needsSpace = false;
        foreach (var rawCharacter in reason)
        {
            var character = rawCharacter is '\r' or '\n' or '\t' ? ' ' : rawCharacter;
            if (char.IsControl(character))
            {
                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                needsSpace = normalized.Length > 0;
                continue;
            }

            if (needsSpace)
            {
                normalized.Append(' ');
                needsSpace = false;
            }

            normalized.Append(character);
        }

        var result = normalized.ToString();
        if (result.Length > maxLength)
        {
            result = result[..maxLength].TrimEnd();
        }

        return result.Length == 0 ? null : result;
    }

    internal static void ValidateTranscriptLength(string transcript)
    {
        if (EstimateTokenCount(transcript) > MaxTranscriptInputTokens)
        {
            throw new InvalidOperationException("Transcript too long for the distillation context window.");
        }
    }

    internal static void ValidateSummary(string summary)
    {
        if (CountWords(summary) > SummaryMaxWords)
        {
            throw new InvalidOperationException($"Summary exceeded the {SummaryMaxWords}-word limit.");
        }
    }

    internal static void ValidateClips(IReadOnlyList<ClipItem> clips)
    {
        if (clips.Count is < MinClipCount or > MaxClipCount)
        {
            throw new InvalidOperationException($"Clip extraction must return {MinClipCount} to {MaxClipCount} clips.");
        }

        if (clips.Any(clip => clip.TimestampSeconds < 0))
        {
            throw new InvalidOperationException("Clip timestamps cannot be negative.");
        }

        if (clips.All(clip => (clip.TimestampSeconds ?? 0) == 0))
        {
            throw new InvalidOperationException("Clip extraction cannot return every clip with timestamp 0.");
        }

        if (clips.Any(clip => QuotedWordCount(clip.Excerpt) > MaxQuotedWordsPerExcerpt))
        {
            throw new InvalidOperationException($"Clip excerpts cannot exceed {MaxQuotedWordsPerExcerpt} quoted words.");
        }
    }

    internal static void ValidateTags(TagsPayload payload)
    {
        ValidateTagDimension("archetype", payload.Archetype, ContentTagVocabulary.Archetypes);
        ValidateTagDimension("bracket", payload.Bracket, ContentTagVocabulary.Brackets);
        ValidateTagDimension("card_category", payload.CardCategory, ContentTagVocabulary.CardCategories);
    }

    internal static string TruncateSummary(string summary)
    {
        summary ??= string.Empty;
        var words = GetWords(summary);
        if (words.Length <= SummaryMaxWords)
        {
            return summary;
        }

        var remaining = summary.AsSpan();
        var lastSentenceEnd = 0;
        for (var index = 0; index < SummaryMaxWords; index++)
        {
            remaining = remaining.TrimStart()[words[index].Length..];
            var word = words[index].AsSpan().TrimEnd("\"'’”)]".AsSpan());
            if (word.IsEmpty || word[^1] is not ('.' or '!' or '?'))
            {
                continue;
            }

            // Why: A lowercase next word can signal an abbreviation within a sentence.
            if (word[^1] == '.' &&
                (IsSummaryTitle(word) || StartsWithLowercase(words[index + 1])))
            {
                continue;
            }

            lastSentenceEnd = summary.Length - remaining.Length;
        }

        return lastSentenceEnd > 0
            ? summary[..lastSentenceEnd]
            : string.Join(" ", words.Take(SummaryMaxWords));
    }

    private static bool IsSummaryTitle(ReadOnlySpan<char> word)
    {
        var start = word.Length - 1;
        while (start > 0 && char.IsLetter(word[start - 1]))
        {
            start--;
        }

        return (start == 0 || !char.IsDigit(word[start - 1])) &&
            SummaryTitleAbbreviations.Contains(word[start..].ToString());
    }

    private static bool StartsWithLowercase(string word)
    {
        var start = 0;
        while (start < word.Length && !char.IsLetterOrDigit(word[start]))
        {
            start++;
        }

        return start < word.Length && char.IsLower(word[start]);
    }

    internal static IReadOnlyList<PrincipleItem> SanitizePrinciples(IReadOnlyList<PrincipleItem?>? principles)
    {
        var sanitized = new List<PrincipleItem>();
        foreach (var principle in principles ?? [])
        {
            if (principle is null || string.IsNullOrWhiteSpace(principle.Heading) || string.IsNullOrWhiteSpace(principle.Body))
            {
                continue;
            }

            sanitized.Add(new PrincipleItem(
                principle.TimestampSeconds is >= 0 ? principle.TimestampSeconds : null,
                principle.Heading.Trim(),
                TruncatePrincipleBody(principle.Body)));
            if (sanitized.Count == MaxPrincipleCount)
            {
                break;
            }
        }

        return sanitized;
    }

    private static string TruncatePrincipleBody(string body)
    {
        body = Regex.Replace(body, @"(^|[\r\n])( *)#", @"$1$2\#");
        var words = 0;
        var lastWordEnd = 0;
        foreach (var word in Regex.EnumerateMatches(body, @"\S+"))
        {
            if (++words > MaxPrincipleBodyWords)
            {
                var lineStart = body.AsSpan(0, word.Index).LastIndexOfAny('\r', '\n') + 1;
                // Keep complete leading lines, unless the first nonblank line alone exceeds the limit.
                return body.AsSpan(0, lineStart).Trim().IsEmpty
                    ? body[..lastWordEnd]
                    : body[..lineStart].TrimEnd();
            }

            lastWordEnd = word.Index + word.Length;
        }

        return body;
    }

    internal static IReadOnlyList<ClipItem> SanitizeClips(IReadOnlyList<ClipItem>? clips)
    {
        return (clips ?? [])
            .Where(clip => clip.TimestampSeconds is null or >= 0)
            // Why: Drop over-cap excerpts to preserve the wording and quotation marks of retained clips.
            .Where(clip => QuotedWordCount(clip.Excerpt) <= MaxQuotedWordsPerExcerpt)
            .Take(MaxClipCount)
            .ToArray();
    }

    internal static TagsPayload SanitizeTags(TagsPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        return new TagsPayload(
            SanitizeTagDimension(payload.Archetype, ContentTagVocabulary.Archetypes),
            SanitizeTagDimension(payload.Bracket, ContentTagVocabulary.Brackets),
            SanitizeTagDimension(payload.CardCategory, ContentTagVocabulary.CardCategories));
    }

    internal static ClassificationPayload SanitizeClassification(ClassificationPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        var verdict = payload.Verdict?.Trim().ToLowerInvariant();
        if (verdict is not "keep" and not "drop")
        {
            throw new InvalidOperationException($"Classification verdict '{payload.Verdict}' is invalid.");
        }

        return new ClassificationPayload(verdict, payload.Reason);
    }

    internal static IReadOnlyList<StatedRuleCandidate> SanitizeStatedRules(
        RulesPayload? payload,
        DateTimeOffset videoDateUtc)
    {
        return (payload?.Rules ?? [])
            .Where(rule => rule is not null)
            .Where(rule => !string.IsNullOrWhiteSpace(rule.Category))
            .Where(rule => StatedRulesMetricVocabulary.Metrics.Contains(rule.Metric))
            .Where(rule => StatedRulesMetricVocabulary.Comparators.Contains(rule.Comparator))
            .Where(rule => rule.ClipTimestampSeconds is null or >= 0)
            .Where(rule => !string.IsNullOrWhiteSpace(rule.SourceClip))
            .Where(rule => rule.Confidence is >= 0d and <= 1d)
            .Where(
                rule => rule.Comparator.Equals("range", StringComparison.OrdinalIgnoreCase)
                    ? rule.Value is null
                      && rule.ValueMin is not null
                      && rule.ValueMax is not null
                      && rule.ValueMin <= rule.ValueMax
                    : rule.Value is not null
                      && rule.ValueMin is null
                      && rule.ValueMax is null)
            .Select(
                rule => new StatedRuleCandidate
                {
                    Category = rule.Category,
                    Metric = rule.Metric,
                    Value = rule.Value,
                    ValueMin = rule.ValueMin,
                    ValueMax = rule.ValueMax,
                    Comparator = rule.Comparator,
                    Condition = rule.Condition,
                    ClipTimestampSeconds = rule.ClipTimestampSeconds,
                    SourceClip = rule.SourceClip,
                    Confidence = rule.Confidence,
                    CardReference = rule.CardReference,
                    CardGrounded = null,
                    VideoDateUtc = videoDateUtc,
                })
            .Take(MaxStatedRulesPerVideo)
            .ToArray();
    }

    internal static void ValidateStatedRules(IReadOnlyList<StatedRuleCandidate> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        foreach (var rule in rules)
        {
            if (!StatedRulesMetricVocabulary.Metrics.Contains(rule.Metric))
            {
                throw new InvalidOperationException($"Stated rule metric '{rule.Metric}' is not in the stated rule vocabulary.");
            }

            if (!StatedRulesMetricVocabulary.Comparators.Contains(rule.Comparator))
            {
                throw new InvalidOperationException($"Stated rule comparator '{rule.Comparator}' is not in the stated rule vocabulary.");
            }

            // Why: a rule must be either a single-value claim or a bounded range claim, never both.
            if (rule.Comparator.Equals("range", StringComparison.OrdinalIgnoreCase))
            {
                if (rule.Value is not null || rule.ValueMin is null || rule.ValueMax is null || rule.ValueMin > rule.ValueMax)
                {
                    throw new InvalidOperationException("Range stated rules require null value plus ordered non-null value_min and value_max.");
                }
            }
            else if (rule.Value is null || rule.ValueMin is not null || rule.ValueMax is not null)
            {
                throw new InvalidOperationException("Non-range stated rules require a single value and null range bounds.");
            }

            if (rule.Confidence is < 0d or > 1d)
            {
                throw new InvalidOperationException("Stated rule confidence must be between 0.0 and 1.0.");
            }

            if (string.IsNullOrWhiteSpace(rule.SourceClip))
            {
                throw new InvalidOperationException("Stated rule source_clip cannot be empty.");
            }

            // Why: provenance is mandatory because later fusion resolves recency conflicts by source video date.
            if (rule.VideoDateUtc == default)
            {
                throw new InvalidOperationException("Stated rule video_date provenance cannot be default.");
            }
        }
    }

    internal static int CountWords(string text)
        => GetWords(text).Length;

    /// <summary>
    /// Counts whitespace-delimited words in outermost quoted spans.
    /// </summary>
    public static int QuotedWordCount(string excerpt)
    {
        var normalized = NormalizeExcerptWhitespace(excerpt);
        var stack = new Stack<char>();
        var spans = new List<string>();
        var begin = 0;

        for (var i = 0; i < normalized.Length; i++)
        {
            var character = normalized[i];
            var previous = i > 0 ? normalized[i - 1] : ' ';
            var next = i + 1 < normalized.Length ? normalized[i + 1] : ' ';
            char kind = '\0';
            var isOpen = false;
            var isClose = false;

            if (character == '“')
            {
                kind = 'd';
                isOpen = true;
            }
            else if (character == '”')
            {
                kind = 'd';
                isClose = true;
            }
            else if (character == '‘')
            {
                kind = 's';
                isOpen = true;
            }
            else if (character == '’' && stack.Count > 0 && !IsWord(next))
            {
                kind = 's';
                isClose = true;
            }
            else if (character == '"')
            {
                kind = 'd';
                if (IsOpeningContext(previous, i == 0))
                {
                    isOpen = !char.IsWhiteSpace(next) || !(stack.Count > 0 && stack.Peek() == 'd');
                    isClose = !isOpen;
                }
                else
                {
                    isClose = stack.Contains('d');
                    isOpen = !isClose;
                }
            }
            else if (character == '\'')
            {
                kind = 's';
                if ((IsWord(previous) && IsWord(next)) || IsElision(normalized, i + 1))
                {
                    kind = '\0';
                }
                else if (IsOpeningContext(previous, i == 0) && !char.IsWhiteSpace(next))
                {
                    isOpen = HasLaterSingleCloser(normalized, i);
                }
                else if (!char.IsWhiteSpace(previous) && !IsWord(next))
                {
                    isClose = stack.Contains('s');
                }
                else if (char.IsPunctuation(previous) && !char.IsWhiteSpace(next))
                {
                    isOpen = HasLaterSingleCloser(normalized, i);
                }
                else
                {
                    kind = '\0';
                }
            }

            if (kind == '\0' || (!isOpen && !isClose))
            {
                continue;
            }
            if (isOpen)
            {
                if (stack.Count == 0)
                {
                    begin = i + 1;
                }
                stack.Push(kind);
            }
            else if (stack.Contains(kind))
            {
                while (stack.Count > 0 && stack.Pop() != kind)
                {
                }

                if (stack.Count == 0)
                {
                    spans.Add(normalized[begin..i]);
                }
            }
        }

        if (stack.Count > 0)
        {
            spans.Add(normalized[begin..]);
        }
        return spans.Where(span => span.Length >= 8).Sum(CountWords);
    }

    internal static string NormalizeExcerptWhitespace(string excerpt)
        => string.Join(' ', GetWords(excerpt));

    private static bool IsOpeningContext(char previous, bool isFirstCharacter)
        => char.IsWhiteSpace(previous) || "([{—-".Contains(previous) || isFirstCharacter;

    private static bool HasLaterSingleCloser(string text, int index)
    {
        for (var i = index + 1; i < text.Length; i++)
        {
            if ((text[i] == '\'' || text[i] == '’') && !char.IsWhiteSpace(text[i - 1]) && !IsWord(i + 1 < text.Length ? text[i + 1] : ' '))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsElision(string text, int start)
    {
        var remainder = text[start..];
        return System.Text.RegularExpressions.Regex.IsMatch(remainder, "^(?:\\d{2}s?|til|tis|twas|em)\\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    private static bool IsWord(char character)
        => char.IsLetterOrDigit(character) || character == '_';

    internal static decimal ComputeProjectedVideoCostUsd(string transcript)
        => LlmTokenPricing.ComputeCostUsd(
            EstimateTokenCount(transcript) * DistillationCallCount,
            CombinedMaxOutputTokens);

    internal static decimal ComputeProjectedCallCostUsd(string transcript, int maxOutputTokens)
        => LlmTokenPricing.ComputeCostUsd(EstimateTokenCount(transcript), maxOutputTokens);

    internal static int EstimateTokenCount(string transcript)
        => Math.Max(1, (int)Math.Ceiling(transcript.Length / 4m));

    private static string[] GetWords(string text)
    {
        text ??= string.Empty;
        return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    }

    private static IReadOnlyList<string> SanitizeTagDimension(
        IReadOnlyList<string>? values,
        IReadOnlySet<string> allowlist)
    {
        if (values is null)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sanitized = new List<string>(values.Count);
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            var canonical = allowlist.FirstOrDefault(allowed => string.Equals(allowed, value, StringComparison.OrdinalIgnoreCase));
            if (canonical is null || !seen.Add(canonical))
            {
                continue;
            }

            sanitized.Add(canonical);
        }

        return sanitized;
    }

    private static void ValidateTagDimension(
        string dimension,
        IReadOnlyList<string> values,
        IReadOnlySet<string> allowlist)
    {
        if (values is null)
        {
            throw new InvalidOperationException($"{dimension} tags cannot be null.");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value) || !allowlist.Contains(value))
            {
                throw new InvalidOperationException($"{dimension} tag '{value}' is not in the content tag vocabulary.");
            }

            if (!seen.Add(value))
            {
                throw new InvalidOperationException($"{dimension} tag '{value}' is duplicated.");
            }
        }
    }
}

/// <summary>JSON payload shape for the summary extraction call.</summary>
internal sealed record SummaryPayload(string Summary);

/// <summary>JSON payload shape for the clip extraction call.</summary>
internal sealed record ClipsPayload(IReadOnlyList<ClipItem> Clips);

/// <summary>JSON payload shape for the classification call.</summary>
internal sealed record ClassificationPayload(string Verdict, string? Reason);

/// <summary>JSON payload shape for the tag extraction call.</summary>
internal sealed record TagsPayload(
    IReadOnlyList<string> Archetype,
    IReadOnlyList<string> Bracket,
    IReadOnlyList<string> CardCategory);

/// <summary>JSON payload shape for the stated-rule selection call.</summary>
internal sealed record SelectPayload(IReadOnlyList<string> Claims);

/// <summary>JSON payload shape for the stated-rule disambiguation call.</summary>
internal sealed record DisambiguatePayload(IReadOnlyList<string> Claims);

/// <summary>JSON payload shape for one stated rule emitted by decompose/reduce.</summary>
internal sealed record StatedRulePayload(
    string Category,
    string Metric,
    double? Value,
    double? ValueMin,
    double? ValueMax,
    string Comparator,
    string? Condition,
    int? ClipTimestampSeconds,
    string SourceClip,
    double Confidence,
    string? CardReference = null);

/// <summary>JSON payload shape for the stated-rule decompose/reduce calls.</summary>
internal sealed record RulesPayload(IReadOnlyList<StatedRulePayload> Rules);

/// <summary>JSON payload shape for the combined extraction call.</summary>
internal sealed record CombinedPayload(
    string Summary,
    IReadOnlyList<ClipItem> Clips,
    IReadOnlyList<string> Archetype,
    IReadOnlyList<string> Bracket,
    IReadOnlyList<string> CardCategory)
{
    public IReadOnlyList<PrincipleItem?>? Principles { get; init; }
}
