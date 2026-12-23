using DeckFlow.Core.Knowledge;
using Xunit;

namespace DeckFlow.Core.Tests;

public sealed class DistillationPromptRegressionTests
{
    [Fact]
    public void SystemPrompts_MatchShippedPhase21Fixtures()
    {
        const string expectedSummaryPrompt = """
            You extract paste-ready deckbuilding summaries from Magic: The Gathering video transcripts for a cEDH/Commander player who will paste the result into an AI chatbot for deck advice.
            Output only JSON matching the supplied schema.
            Lead with the video's deckbuilding thesis and main arguments, including the reasoning it gives. Include specific cards, deckbuilding decisions, and notable includes or cuts as examples that support those arguments.
            Use exact Magic: The Gathering card names when the transcript makes the card clear. If a name is garbled by auto-caption errors and you cannot identify the card confidently, keep the transcript's wording and mark it uncertain with (?); do not substitute a different card you are guessing at.
            State only what the video claims; do not add strategy, synergies, or card interactions the video did not state.
            Do not recap plot, host personality, sponsor reads, or channel housekeeping.
            Keep the summary 400 words or fewer, plain prose, and grounded only in the transcript.
            """;
        const string expectedClassificationPrompt = """
            You classify Magic: The Gathering video transcripts for the Content KB.
            Output only JSON matching the supplied schema.
            KEEP any transcript that contains at least one substantial Commander/cEDH lesson a player can apply, including named cards with reasoning, slot philosophy, cut decisions, synergy decisions, deckbuilding principles or heuristics, mulligan decisions, threat assessment, play-pattern or sequencing advice, politics or table strategy, game-theory or meta reasoning, or stated gameplay/philosophy principles even when no specific card names are present.
            DROP transcripts that are mostly trivia or quiz content, set or news or spoiler commentary with no practical application, pure promotional or announcement or housekeeping or intro material, or budget-pool reveals without deckbuilding or gameplay guidance.
            When in doubt, keep.
            """;
        const string expectedPrinciplesPrompt = """
            You extract teachable deckbuilding principles and instructions from Magic: The Gathering video transcripts.
            Output only JSON matching the supplied schema.
            Write one entry per distinct section or idea that teaches deckbuilding theory or instructions, in video order. Give each entry a short heading naming the idea and a body that states the principle, the reasoning the video gives, and any concrete procedure.
            Reproduce every item in any question list, checklist, numbered procedure, or numerical rule of thumb, with one item per line starting with "- ". Never collapse the items into a summary sentence.
            If a question list, checklist, or step list does not fit in 150 words, continue it in the next entry with the same heading plus "(continued)". Keep one item per line and never summarize the list.
            Use card names only as the video's examples of a principle.
            Return up to 20 entries, each with a body of 150 words or fewer. Return an empty principles array if the video has no generalizable theory or instructions, such as pure gameplay.
            Use timestamp_seconds only from an explicit [mm:ss] marker present in the transcript at or just before the advice moment. If no marker is nearby, set timestamp_seconds to null; never estimate, invent, or interpolate a time.
            State only what the video says. Skip intros, sponsor reads, housekeeping, and closers.
            """;
        const string expectedClipsPrompt = """
            You extract useful key clips from Magic: The Gathering video transcripts. Aim for about one clip per two minutes of video, with at least 3 and at most 15 clips.
            Output only JSON matching the supplied schema.
            Use timestamp_seconds only from an explicit [mm:ss] marker present in the transcript at or just before the advice moment. If no marker is nearby, still return the clip but set its timestamp_seconds to null rather than estimating; never invent or interpolate a time.
            Give equal preference to clips that clearly state a principle, instruction, or heuristic and clips that name a specific card with a reason.
            Prefer clips from the middle roughly 80% of the runtime, and avoid intros, housekeeping, sponsor reads, and closers.
            Excerpts must quote or faithfully paraphrase the transcript; do not add card names, numbers, or claims that were not spoken.
            Quote at most 25 words in total per excerpt, otherwise paraphrase without quotation marks.
            """;
        var expectedTagsPrompt =
            "You infer candidate Content KB tags from Magic: The Gathering video transcripts. "
            + "Output only JSON matching the supplied schema. "
            + "Choose ONLY from these allowlists; do not invent new values. "
            + "Tag only the DOMINANT topics; if a category is merely mentioned in passing, do not tag it. "
            + "Use at most 3 archetype tags, at most 2 bracket tags, and at most 5 card-category tags. "
            + "If no dominant theme is clear, still output at least 1 tag per dimension. "
            + "Archetype: voltron, aristocrats, stax, combo, control, tokens, spellslinger, reanimator, blink, tribal, lands, ramp, aggro, midrange, value-engine. "
            + "Bracket: Exhibition, Battlecruiser, Clash, High-Power, Unlimited, cEDH. "
            + "Card category: ramp, removal, draw, finishers, win-cons, counter, protection, board-wipe, tutor, recursion, utility.";
        var expectedCombinedPrompt =
            """
            You extract a paste-ready deckbuilding summary, principles and instructions, key clips, and Content KB tags from a Magic: The Gathering video transcript.
            Output only JSON matching the supplied schema.

            SUMMARY:
            You extract paste-ready deckbuilding summaries from Magic: The Gathering video transcripts for a cEDH/Commander player who will paste the result into an AI chatbot for deck advice.
            Output only JSON matching the supplied schema.
            Lead with the video's deckbuilding thesis and main arguments, including the reasoning it gives. Include specific cards, deckbuilding decisions, and notable includes or cuts as examples that support those arguments.
            Use exact Magic: The Gathering card names when the transcript makes the card clear. If a name is garbled by auto-caption errors and you cannot identify the card confidently, keep the transcript's wording and mark it uncertain with (?); do not substitute a different card you are guessing at.
            State only what the video claims; do not add strategy, synergies, or card interactions the video did not state.
            Do not recap plot, host personality, sponsor reads, or channel housekeeping.
            Keep the summary 400 words or fewer, plain prose, and grounded only in the transcript.

            PRINCIPLES AND INSTRUCTIONS:
            You extract teachable deckbuilding principles and instructions from Magic: The Gathering video transcripts.
            Output only JSON matching the supplied schema.
            Write one entry per distinct section or idea that teaches deckbuilding theory or instructions, in video order. Give each entry a short heading naming the idea and a body that states the principle, the reasoning the video gives, and any concrete procedure.
            Reproduce every item in any question list, checklist, numbered procedure, or numerical rule of thumb, with one item per line starting with "- ". Never collapse the items into a summary sentence.
            If a question list, checklist, or step list does not fit in 150 words, continue it in the next entry with the same heading plus "(continued)". Keep one item per line and never summarize the list.
            Use card names only as the video's examples of a principle.
            Return up to 20 entries, each with a body of 150 words or fewer. Return an empty principles array if the video has no generalizable theory or instructions, such as pure gameplay.
            Use timestamp_seconds only from an explicit [mm:ss] marker present in the transcript at or just before the advice moment. If no marker is nearby, set timestamp_seconds to null; never estimate, invent, or interpolate a time.
            State only what the video says. Skip intros, sponsor reads, housekeeping, and closers.

            KEY CLIPS:
            You extract useful key clips from Magic: The Gathering video transcripts. Aim for about one clip per two minutes of video, with at least 3 and at most 15 clips.
            Output only JSON matching the supplied schema.
            Use timestamp_seconds only from an explicit [mm:ss] marker present in the transcript at or just before the advice moment. If no marker is nearby, still return the clip but set its timestamp_seconds to null rather than estimating; never invent or interpolate a time.
            Give equal preference to clips that clearly state a principle, instruction, or heuristic and clips that name a specific card with a reason.
            Prefer clips from the middle roughly 80% of the runtime, and avoid intros, housekeeping, sponsor reads, and closers.
            Excerpts must quote or faithfully paraphrase the transcript; do not add card names, numbers, or claims that were not spoken.
            Quote at most 25 words in total per excerpt, otherwise paraphrase without quotation marks.

            TAGS:
            """
            + expectedTagsPrompt;

        Assert.Equal(expectedSummaryPrompt, DistillationSchemas.SummarySystemPrompt);
        Assert.Equal(expectedClassificationPrompt, DistillationSchemas.ClassificationSystemPrompt);
        Assert.Equal(expectedPrinciplesPrompt, DistillationSchemas.PrinciplesSystemPrompt);
        Assert.Equal(expectedClipsPrompt, DistillationSchemas.ClipsSystemPrompt);
        Assert.Equal(expectedTagsPrompt, DistillationSchemas.TagsSystemPrompt);
        Assert.Equal(expectedCombinedPrompt, DistillationSchemas.CombinedSystemPrompt);
        Assert.Contains("SUMMARY:", DistillationSchemas.CombinedSystemPrompt, StringComparison.Ordinal);
        Assert.Contains("KEY CLIPS:", DistillationSchemas.CombinedSystemPrompt, StringComparison.Ordinal);
        Assert.Contains("TAGS:", DistillationSchemas.CombinedSystemPrompt, StringComparison.Ordinal);
        Assert.Contains("mulligan decisions", DistillationSchemas.ClassificationSystemPrompt, StringComparison.Ordinal);
        Assert.Contains("no specific card names are present", DistillationSchemas.ClassificationSystemPrompt, StringComparison.Ordinal);
        Assert.DoesNotContain("meta or format philosophy with no actionable deckbuilding advice", DistillationSchemas.ClassificationSystemPrompt, StringComparison.Ordinal);
    }

    [Fact]
    public void CombinedPrompt_PrinciplesBlock_MatchesStandalonePrompt()
    {
        Assert.Contains(
            "PRINCIPLES AND INSTRUCTIONS:\n" + DistillationSchemas.PrinciplesSystemPrompt + "\n\nKEY CLIPS:",
            DistillationSchemas.CombinedSystemPrompt);
    }

    [Fact]
    public void ClipsPrompt_QuoteCapSentence_IsPresent()
    {
        const string quoteCapSentence = "Quote at most 25 words in total per excerpt, otherwise paraphrase without quotation marks.";

        Assert.Contains(quoteCapSentence, DistillationSchemas.ClipsSystemPrompt, StringComparison.Ordinal);
        Assert.Contains(quoteCapSentence, DistillationSchemas.CombinedSystemPrompt, StringComparison.Ordinal);
        Assert.Equal(
            DistillationSchemas.ClipsSystemPrompt.Split("\n").Single(line => line.Contains("Quote at most 25 words", StringComparison.Ordinal)).Trim(),
            DistillationSchemas.CombinedSystemPrompt.Split("\n").Single(line => line.Contains("Quote at most 25 words", StringComparison.Ordinal)).Trim());
    }

    [Fact]
    public void CombinedPrompt_QuoteCapSentence_IsPresent()
    {
        const string quoteCapSentence = "Quote at most 25 words in total per excerpt, otherwise paraphrase without quotation marks.";

        Assert.Contains(quoteCapSentence, DistillationSchemas.CombinedSystemPrompt, StringComparison.Ordinal);
        Assert.Contains(quoteCapSentence, DistillationSchemas.ClipsSystemPrompt, StringComparison.Ordinal);
        Assert.Equal(
            quoteCapSentence,
            DistillationSchemas.CombinedSystemPrompt.Split("\n").Single(line => line.Contains("Quote at most 25 words", StringComparison.Ordinal)).Trim());
    }

    [Fact]
    public void ResponseFormatSchemas_MatchShippedPhase21Fixtures()
    {
        const string expectedSummarySchema = """
            {"type":"object","additionalProperties":false,
             "properties":{"summary":{"type":"string"}},
             "required":["summary"]}
            """;
        const string expectedClipsSchema = """
            {"type":"object","additionalProperties":false,
             "properties":{"clips":{"type":"array","items":{
                "type":"object","additionalProperties":false,
                "properties":{
                    "timestamp_seconds":{"type":["integer","null"]},
                    "excerpt":{"type":"string"}},
                "required":["timestamp_seconds","excerpt"]}}},
             "required":["clips"]}
            """;
        const string expectedTagsSchema = """
            {"type":"object","additionalProperties":false,
             "properties":{
                "archetype":{"type":"array","items":{"type":"string"}},
                "bracket":{"type":"array","items":{"type":"string"}},
                "card_category":{"type":"array","items":{"type":"string"}}},
             "required":["archetype","bracket","card_category"]}
            """;
        const string expectedPrinciplesSchema = """
            {"type":"object","additionalProperties":false,
             "properties":{"principles":{"type":"array","items":{
                "type":"object","additionalProperties":false,
                "properties":{
                    "timestamp_seconds":{"type":["integer","null"]},
                    "heading":{"type":"string"},
                    "body":{"type":"string"}},
                "required":["timestamp_seconds","heading","body"]}}},
             "required":["principles"]}
            """;
        const string expectedCombinedSchema = """
            {"type":"object","additionalProperties":false,
             "properties":{
                "summary":{"type":"string"},
                "principles":{"type":"array","items":{
                    "type":"object","additionalProperties":false,
                    "properties":{
                        "timestamp_seconds":{"type":["integer","null"]},
                        "heading":{"type":"string"},
                        "body":{"type":"string"}},
                    "required":["timestamp_seconds","heading","body"]}},
                "clips":{"type":"array","items":{
                    "type":"object","additionalProperties":false,
                    "properties":{
                        "timestamp_seconds":{"type":["integer","null"]},
                        "excerpt":{"type":"string"}},
                    "required":["timestamp_seconds","excerpt"]}},
                "archetype":{"type":"array","items":{"type":"string"}},
                "bracket":{"type":"array","items":{"type":"string"}},
                "card_category":{"type":"array","items":{"type":"string"}}},
             "required":["summary","principles","clips","archetype","bracket","card_category"]}
            """;

        Assert.Equal(expectedSummarySchema, DistillationSchemas.SummarySchema);
        Assert.Equal(expectedClipsSchema, DistillationSchemas.ClipsSchema);
        Assert.Equal(expectedTagsSchema, DistillationSchemas.TagsSchema);
        Assert.Equal(expectedPrinciplesSchema, DistillationSchemas.PrinciplesSchema);
        Assert.Equal(expectedCombinedSchema, DistillationSchemas.CombinedSchema);
    }

    [Fact]
    public void StatedRulesPrompts_MatchShippedFixtures()
    {
        const string expectedSelectSchema = """
            {"type":"object","additionalProperties":false,
             "properties":{"claims":{"type":"array","items":{"type":"string"}}},
             "required":["claims"]}
            """;
        const string expectedDisambiguateSchema = """
            {"type":"object","additionalProperties":false,
             "properties":{"claims":{"type":"array","items":{"type":"string"}}},
             "required":["claims"]}
            """;
        const string expectedDecomposeSchema = """
            {"type":"object","additionalProperties":false,
             "properties":{"rules":{"type":"array","items":{
                "type":"object","additionalProperties":false,
                "properties":{
                    "category":{"type":"string"},
                    "metric":{"type":"string"},
                    "value":{"type":["number","null"]},
                    "value_min":{"type":["number","null"]},
                    "value_max":{"type":["number","null"]},
                    "comparator":{"type":"string"},
                    "condition":{"type":["string","null"]},
                    "clip_timestamp_seconds":{"type":["integer","null"]},
                    "source_clip":{"type":"string"},
                    "confidence":{"type":"number"},
                    "card_reference":{"type":["string","null"]}},
                "required":["category","metric","value","value_min","value_max","comparator","condition","clip_timestamp_seconds","source_clip","confidence"]}}},
             "required":["rules"]}
            """;
        const string expectedReduceSchema = """
            {"type":"object","additionalProperties":false,
             "properties":{"rules":{"type":"array","items":{
                "type":"object","additionalProperties":false,
                "properties":{
                    "category":{"type":"string"},
                    "metric":{"type":"string"},
                    "value":{"type":["number","null"]},
                    "value_min":{"type":["number","null"]},
                    "value_max":{"type":["number","null"]},
                    "comparator":{"type":"string"},
                    "condition":{"type":["string","null"]},
                    "clip_timestamp_seconds":{"type":["integer","null"]},
                    "source_clip":{"type":"string"},
                    "confidence":{"type":"number"},
                    "card_reference":{"type":["string","null"]}},
                "required":["category","metric","value","value_min","value_max","comparator","condition","clip_timestamp_seconds","source_clip","confidence"]}}},
             "required":["rules"]}
            """;
        const string expectedSelectPrompt = """
            You select transcript sentences that state concrete Magic: The Gathering deckbuilding rules or heuristics.
            Output only JSON matching the supplied schema.
            Keep only claims that assert a measurable deckbuilding target, threshold, comparison, include or cut rule, or conditional heuristic grounded in the transcript.
            Drop opinions, jokes, questions, table-talk, sponsor reads, housekeeping, and instructions that do not state a deckbuilding rule.
            Preserve the transcript's wording closely enough that later stages can trace the claim back to the source; do not add card names, numbers, or conditions that were not stated.
            If a sentence is partly useful, keep only the rule-bearing portion rather than surrounding filler.
            """;
        const string expectedDisambiguatePrompt = """
            You rewrite selected Magic: The Gathering deckbuilding claims so each one is explicit, self-contained, and ready for rule decomposition.
            Output only JSON matching the supplied schema.
            Resolve pronouns, shorthand, and vague references using nearby transcript context when the reference is clear.
            Keep the claim faithful to the transcript; do not invent card names, numbers, archetypes, or conditions that were not stated.
            If a claim remains irreducibly ambiguous after using local context, omit it instead of guessing.
            Return only claims that can still be traced to a specific statement in the transcript.
            """;
        var expectedDecomposePrompt =
            "You decompose Magic: The Gathering deckbuilding claims into atomic measurable stated rules. "
            + "Output only JSON matching the supplied schema. "
            + "Use only the transcript as evidence; do not add card names, thresholds, or conditions that were not stated. "
            + "Emit one rule per distinct measurable claim. "
            + "Choose metric ONLY from this allowlist: "
            + "ramp, removal, draw, finishers, win-cons, counter, protection, board-wipe, tutor, recursion, utility, karsten:target_lands, karsten:land_delta, karsten:health_score, combo_density:included_per_deck, land_count, interaction, opener_probability, pip_distribution, power_level_philosophy. "
            + "Choose comparator ONLY from this allowlist: "
            + "gte, lte, eq, range. "
            + "Use value for gte, lte, or eq rules, and set value_min plus value_max for range rules. "
            + "Leave condition null unless the transcript states a real qualifier such as an archetype, curve, color, bracket, or matchup constraint. "
            + "Use clip_timestamp_seconds only when the transcript chunk includes an explicit nearby timestamp marker; otherwise return null. "
            + "Set source_clip to a faithful quote or tight paraphrase of the supporting transcript span. "
            + "Set confidence on a 0 to 1 scale. "
            + "When a rule names a specific card, populate card_reference with that card name; otherwise omit card_reference or set it to null. "
            + "If a claim cannot be expressed as an atomic measurable rule with these fields, omit it.";
        var expectedReducePrompt =
            "You merge near-duplicate Magic: The Gathering stated rules collected from multiple transcript chunks. "
            + "Output only JSON matching the supplied schema. "
            + "Use only the provided rule candidates; do not invent new evidence, card names, numbers, or conditions. "
            + "Choose metric ONLY from this allowlist: "
            + "ramp, removal, draw, finishers, win-cons, counter, protection, board-wipe, tutor, recursion, utility, karsten:target_lands, karsten:land_delta, karsten:health_score, combo_density:included_per_deck, land_count, interaction, opener_probability, pip_distribution, power_level_philosophy. "
            + "Choose comparator ONLY from this allowlist: "
            + "gte, lte, eq, range. "
            + "Merge candidates only when they express the same underlying rule; otherwise keep them separate. "
            + "Prefer the clearest phrasing, preserve a stated condition when one materially narrows the rule, and keep card_reference only when the surviving rule still names a specific card. "
            + "Use value for gte, lte, or eq rules, and value_min plus value_max for range rules. "
            + "Carry forward clip_timestamp_seconds only from an explicit timestamp already present in the candidates; never invent one. "
            + "Set source_clip to the best supporting quote or tight paraphrase among the provided candidates, and set confidence on a 0 to 1 scale. "
            + "Return only the reduced rules.";

        Assert.Equal(expectedSelectSchema, DistillationSchemas.StatedRulesSelectSchema);
        Assert.Equal(expectedDisambiguateSchema, DistillationSchemas.StatedRulesDisambiguateSchema);
        Assert.Equal(expectedDecomposeSchema, DistillationSchemas.StatedRulesDecomposeSchema);
        Assert.Equal(expectedReduceSchema, DistillationSchemas.StatedRulesReduceSchema);
        Assert.Equal(expectedSelectPrompt, DistillationSchemas.StatedRulesSelectSystemPrompt);
        Assert.Equal(expectedDisambiguatePrompt, DistillationSchemas.StatedRulesDisambiguateSystemPrompt);
        Assert.Equal(expectedDecomposePrompt, DistillationSchemas.StatedRulesDecomposeSystemPrompt);
        Assert.Equal(expectedReducePrompt, DistillationSchemas.StatedRulesReduceSystemPrompt);
    }
}
