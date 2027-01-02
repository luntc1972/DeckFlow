namespace DeckFlow.Core.Goldfish;

/// <summary>Applies validated interpretations to eligible Oracle lines of a profiled deck.</summary>
public static class GoldfishReadingApplicator
{
    /// <summary>Returns a new deck when any readings take effect, preserving the original profile.</summary>
    /// <exception cref="ArgumentException">The reader reported validation errors.</exception>
    public static GoldfishReadingApplication Apply(GoldfishDeck deck, GoldfishReadingResult result)
    {
        if (result.Errors.Count > 0)
        {
            throw new ArgumentException("Readings with validation errors cannot be applied.", nameof(result));
        }

        var profiles = deck.Commanders.Concat(deck.Library).Distinct().ToLookup(card => card.Name, StringComparer.OrdinalIgnoreCase);
        var replacements = new Dictionary<GoldfishCard, Dictionary<int, GoldfishReading>>();
        var accepted = new List<GoldfishReading>();
        var applied = new List<GoldfishReading>();
        var warnings = new List<string>(result.Warnings);
        foreach (GoldfishReading reading in result.Readings)
        {
            if (!profiles.Contains(reading.Card))
            {
                warnings.Add($"{reading.Card}: card is not in the deck.");
                continue;
            }

            string line = GoldfishReadingReader.NormalizeLine(reading.Line);
            string ruleLine = GoldfishCardProfiler.RuleLine(reading.Line);
            bool matched = false;
            foreach (GoldfishCard profile in profiles[reading.Card])
            {
                // A creature front face can have a planeswalker ability on its reverse.
                if (GoldfishLoyaltyMode.IsCostLine(line))
                {
                    warnings.Add($"{profile.Name}: skipped saved reading for \"{reading.Line}\" because it requires a loyalty activation.");
                    continue;
                }

                if (GoldfishRuleOwnership.OwnsNativeLine(profile, ruleLine))
                {
                    warnings.Add($"{profile.Name}: skipped saved reading for \"{reading.Line}\" because a native ability owns this line.");
                    continue;
                }

                if (profile.Rules.Any(rule => rule.Line == ruleLine
                    || (rule.Actions[0].Token is not null && GoldfishCardProfiler.RuleLine(rule.Line) == ruleLine)))
                {
                    throw new InvalidDataException($"{profile.Name}: saved reading conflicts with card rule for \"{reading.Line}\".");
                }

                int[] indexes = Enumerable.Range(0, profile.Lines.Count)
                    .Where(index => profile.Lines[index].NeedsReading && GoldfishReadingReader.NormalizeLine(profile.Lines[index].Text) == line)
                    .ToArray();
                if (indexes.Length != 1)
                {
                    warnings.Add($"{profile.Name}: expected one partly read or unread line matching \"{reading.Line}\". Found {indexes.Length}.");
                    continue;
                }

                if (reading.Outcome == GoldfishReadingOutcome.CannotBeExpressed)
                {
                    matched = true;
                    continue;
                }

                if (HasProtectedEffect(profile, indexes[0]))
                {
                    warnings.Add($"{profile.Name}: \"{reading.Line}\" has a protected mana or search effect.");
                    continue;
                }

                if (!replacements.TryGetValue(profile, out var lines))
                {
                    lines = new Dictionary<int, GoldfishReading>();
                    replacements.Add(profile, lines);
                }

                lines.Add(indexes[0], reading);
                matched = true;
            }

            if (matched)
            {
                accepted.Add(reading);
                if (reading.Outcome != GoldfishReadingOutcome.CannotBeExpressed)
                {
                    applied.Add(reading);
                }
            }
        }

        if (applied.Count == 0)
        {
            return new(deck, Array.Empty<GoldfishReading>(), warnings.AsReadOnly()) { AcceptedReadings = accepted.AsReadOnly() };
        }

        var updated = replacements.ToDictionary(pair => pair.Key, pair => ReplaceLines(pair.Key, pair.Value));
        // Apply the selected interpretation in place of the native effects for this Oracle line.
        GoldfishCard Replace(GoldfishCard card) => updated.GetValueOrDefault(card, card);
        return new(new GoldfishDeck(deck.Commanders.Select(Replace).ToArray(), deck.Library.Select(Replace).ToArray(), deck.Combos, deck.CardRules),
            applied.AsReadOnly(), warnings.AsReadOnly())
        { AcceptedReadings = accepted.AsReadOnly() };
    }

    /// <summary>Checks whether a supported native effect prevents replacing the line.</summary>
    private static bool HasProtectedEffect(GoldfishCard card, int line)
    {
        for (int index = 0; index < card.EffectLineIndexes.Count && index < card.Effects.Count; index++)
        {
            if (card.EffectLineIndexes[index] == line && card.Effects[index].Kind is
                GoldfishCard.EffectKind.AdditionalLand or GoldfishCard.EffectKind.LandsFromHand or GoldfishCard.EffectKind.LandsFromTop
                or GoldfishCard.EffectKind.UntappedLands or GoldfishCard.EffectKind.LegendaryCreatureMana or GoldfishCard.EffectKind.RevealLands
                or GoldfishCard.EffectKind.ChargedSpacecraftSearch or GoldfishCard.EffectKind.ArtifactTapMana
                or GoldfishCard.EffectKind.OpponentDrawTax)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Builds the updated line statuses after applying the selected readings.</summary>
    private static GoldfishCard ReplaceLines(GoldfishCard card, Dictionary<int, GoldfishReading> replacements)
    {
        var lines = card.Lines.ToArray();
        if (card.SpellMode is { Choice: not 0 } && replacements.Values.Any(reading => reading.Effects.Count > 0))
        {
            // A saved mode takes precedence over the bundled policy. Never execute both.
            card = card with { SpellMode = null, TableInteraction = default, IsTargetedRemoval = false };
        }
        if (card.WithoutNewRemoval is { } baseline && replacements.Values.Any(reading => reading.Effects.Count > 0))
        {
            for (int index = 0; index < baseline.FrontLines.Count; index++)
            {
                if (lines[index].Status is not (GoldfishLineStatus.AiRead or GoldfishLineStatus.Approximate))
                {
                    lines[index] = baseline.FrontLines[index];
                }
            }

            card = card with { IsTargetedRemoval = false, TableInteraction = baseline.Interaction, WithoutNewRemoval = null };
        }
        var effects = new List<GoldfishCard.Effect>();
        var indexes = new List<int>();
        var pending = new Queue<int>(replacements.Keys.Order());
        for (int index = 0; index < card.Effects.Count; index++)
        {
            int line = index < card.EffectLineIndexes.Count ? card.EffectLineIndexes[index] : -1;
            while (pending.TryPeek(out int next) && next <= line)
            {
                AddReading(pending.Dequeue());
            }

            if (!replacements.ContainsKey(line))
            {
                effects.Add(card.Effects[index]);
                indexes.Add(line);
            }
        }

        while (pending.TryDequeue(out int remaining))
        {
            AddReading(remaining);
        }

        return card with
        {
            Lines = Array.AsReadOnly(lines),
            Effects = effects.AsReadOnly(),
            EffectLineIndexes = indexes.AsReadOnly(),
            IsModelled = card.HasModelledRole || effects.Count > 0 || card.SimulationNote is not null || card.Rules.Count > 0,
        };

        // Append the replacement effects and keep their line indexes aligned.
        void AddReading(int index)
        {
            GoldfishReading reading = replacements[index];
            lines[index] = lines[index] with
            {
                Status = reading.Outcome == GoldfishReadingOutcome.Approximate ? GoldfishLineStatus.Approximate : GoldfishLineStatus.AiRead,
                ApproximationReason = reading.Reason,
            };
            IReadOnlyList<GoldfishCard.Effect> newEffects = replacements[index].Effects;
            effects.AddRange(newEffects.Select(effect => effect with { MinimumCharge = lines[index].MinimumCharge }));
            indexes.AddRange(Enumerable.Repeat(index, newEffects.Count));
        }
    }
}
