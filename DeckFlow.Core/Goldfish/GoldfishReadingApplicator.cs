namespace DeckFlow.Core.Goldfish;

/// <summary>Applies validated interpretations to eligible Oracle lines of a profiled deck.</summary>
public static class GoldfishReadingApplicator
{
    /// <summary>Returns a new deck when any readings take effect, preserving the original profile.</summary>
    /// <exception cref="ArgumentException">The reader reported validation errors.</exception>
    public static GoldfishReadingApplication Apply(GoldfishDeck deck, GoldfishReadingResult result, bool table = false) =>
        Apply(deck, result, shipped: false, table);

    /// <summary>Applies only the shipped readings indexed for cards in this deck.</summary>
    internal static GoldfishReadingApplication ApplyShipped(GoldfishDeck deck, ILookup<string, GoldfishReading> rules)
    {
        if (rules.Count == 0)
        {
            return new(deck, Array.Empty<GoldfishReading>(), Array.Empty<string>());
        }

        GoldfishReading[] readings = deck.Commanders.Concat(deck.Library).Select(card => card.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(name => rules[name]).ToArray();
        return readings.Length == 0
            ? new(deck, Array.Empty<GoldfishReading>(), Array.Empty<string>())
            : Apply(deck, new GoldfishReadingResult(readings, Array.Empty<string>()), shipped: true, table: false);
    }

    /// <summary>Matches readings with the eligibility and warnings for their source.</summary>
    private static GoldfishReadingApplication Apply(GoldfishDeck deck, GoldfishReadingResult result, bool shipped, bool table)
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
                if (!shipped)
                {
                    warnings.Add($"{reading.Card}: card is not in the deck.");
                }

                continue;
            }

            string line = GoldfishReadingReader.NormalizeLine(reading.Line);
            bool hasEffects = reading.EffectCount > 0;
            bool matched = false;
            foreach (GoldfishCard profile in profiles[reading.Card])
            {
                if (!shipped && hasEffects && profile.SimulationNote is { } note
                    && profile.Lines.Any(candidate => GoldfishPlayer.PlaysLine(profile, candidate, table)
                        && GoldfishReadingReader.NormalizeLine(candidate.Text) == line))
                {
                    warnings.Add($"{profile.Name}: reading for \"{reading.Line}\" was refused because the simulator already plays it: \"{note}\"");
                    continue;
                }

                int[] indexes = Enumerable.Range(0, profile.Lines.Count)
                    .Where(index => Eligible(profile.Lines[index], shipped)
                        && GoldfishReadingReader.NormalizeLine(profile.Lines[index].Text) == line)
                    .ToArray();
                if (!shipped && indexes.Length > 1)
                {
                    int[] ruleIndexes = Array.FindAll(indexes, index => profile.Lines[index].FromCardRule);
                    if (ruleIndexes.Length == 1)
                    {
                        indexes = ruleIndexes;
                    }
                }

                if (indexes.Length != 1)
                {
                    if (!shipped)
                    {
                        warnings.Add($"{profile.Name}: expected one partly read or unread line matching \"{reading.Line}\". Found {indexes.Length}.");
                    }

                    continue;
                }

                if (reading.Outcome == GoldfishReadingOutcome.CannotBeExpressed)
                {
                    matched = true;
                    continue;
                }

                int index = indexes[0];
                if (reading.Effects.Any(effect => effect.SacrificesSource)
                    && (profile.IsCreature || profile.IsLand || profile.HasLandFace || profile.PermanentMana.Amount > 0
                        || profile.ConditionalMana != GoldfishCard.ManaCondition.None || profile.SacrificeMana.Amount > 0
                        || profile.LandMana.Amount > 0 || GoldfishPlayer.ManaModel(profile.Name) is not null))
                {
                    warnings.Add($"{profile.Name}: \"{reading.Line}\" cannot use sacrificesSource on a creature, land or mana maker.");
                    continue;
                }

                if (reading.Search is not null)
                {
                    if (profile.IsLand)
                    {
                        warnings.Add($"{profile.Name}: \"{reading.Line}\" cannot add a search to a land.");
                        continue;
                    }

                    if ((profile.Search is not null && !profile.SearchFromReading)
                        || profile.LandsToBattlefield + profile.LandsToHand > 0 || profile.SearchesXLands)
                    {
                        warnings.Add($"{profile.Name}: \"{reading.Line}\" cannot add a search to a card with a native search.");
                        continue;
                    }

                    if (profile.SearchFromReading && profile.SearchLineIndex != index)
                    {
                        warnings.Add($"{profile.Name}: \"{reading.Line}\" cannot add a search when another line already has a search from a reading.");
                        continue;
                    }
                }

                if ((hasEffects && !profile.SearchFromReading && profile.SearchLineIndex == index)
                    || HasProtectedEffect(profile, index, protectOpponentDrawTax: shipped))
                {
                    warnings.Add($"{profile.Name}: \"{reading.Line}\" has a protected mana or search effect.");
                    continue;
                }

                if (!profile.IsLand && reading.Effects.Any(effect => effect.Trigger == GoldfishCard.Trigger.LandEnters))
                {
                    warnings.Add($"{profile.Name}: \"{reading.Line}\" uses landEnters, which requires a land card.");
                    continue;
                }

                if (profile.IsLand && reading.Effects.Any(effect => effect.Trigger == GoldfishCard.Trigger.Resolution
                    || (shipped && effect.Trigger is GoldfishCard.Trigger.EntersOrAttacks or GoldfishCard.Trigger.EntersAndUpkeep)))
                {
                    warnings.Add($"{profile.Name}: \"{reading.Line}\" has a trigger that cannot run when a land enters.");
                    continue;
                }

                if (shipped && profile.Lines[index].Status == GoldfishLineStatus.PartlyRead
                    && !profile.EffectLineIndexes.Contains(index))
                {
                    warnings.Add($"{profile.Name}: \"{reading.Line}\" has a native effect that cannot be replaced by a shipped rule.");
                    continue;
                }

                if (profile.Lines[index].BackFace)
                {
                    warnings.Add($"{profile.Name}: reading for back-face line \"{reading.Line}\" was applied to the front face.");
                }

                if (shipped && profile.SimulationNote is { } shippedNote)
                {
                    warnings.Add($"{profile.Name}: shipped reading for \"{reading.Line}\" was refused because of the simulation note: {shippedNote}");
                    continue;
                }

                if (!replacements.TryGetValue(profile, out var lines))
                {
                    lines = new Dictionary<int, GoldfishReading>();
                    replacements.Add(profile, lines);
                }

                lines.Add(index, reading);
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

        var updated = replacements.ToDictionary(pair => pair.Key, pair => ReplaceLines(pair.Key, pair.Value, shipped));
        // Apply the selected interpretation in place of the native effects for this Oracle line.
        GoldfishCard Replace(GoldfishCard card) => updated.GetValueOrDefault(card, card);
        return new(new GoldfishDeck(deck.Commanders.Select(Replace).ToArray(), deck.Library.Select(Replace).ToArray(), deck.Combos),
            applied.AsReadOnly(), warnings.AsReadOnly())
        { AcceptedReadings = accepted.AsReadOnly() };
    }

    /// <summary>Limits shipped rules to incomplete front lines and lets user readings override shipped rules.</summary>
    private static bool Eligible(GoldfishOracleLine line, bool shipped) =>
        shipped ? !line.BackFace && line.NeedsReading : line.NeedsReading || line.FromCardRule;

    /// <summary>Protects native effects, including the opponent draw tax for shipped readings.</summary>
    private static bool HasProtectedEffect(GoldfishCard card, int line, bool protectOpponentDrawTax)
    {
        for (int index = 0; index < card.EffectLineIndexes.Count && index < card.Effects.Count; index++)
        {
            var kind = card.Effects[index].Kind;
            if (card.EffectLineIndexes[index] == line && (kind is
                GoldfishCard.EffectKind.AdditionalLand or GoldfishCard.EffectKind.LandsFromHand or GoldfishCard.EffectKind.LandsFromTop
                or GoldfishCard.EffectKind.UntappedLands or GoldfishCard.EffectKind.LegendaryCreatureMana or GoldfishCard.EffectKind.RevealLands
                or GoldfishCard.EffectKind.ChargedSpacecraftSearch or GoldfishCard.EffectKind.ArtifactBlueMana
                || (protectOpponentDrawTax && kind == GoldfishCard.EffectKind.OpponentDrawTax)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Builds the updated line statuses after applying the selected readings.</summary>
    private static GoldfishCard ReplaceLines(GoldfishCard card, Dictionary<int, GoldfishReading> replacements, bool shipped)
    {
        var lines = card.Lines.ToArray();
        if (!shipped && card.WithoutNewRemoval is { } baseline && replacements.Values.Any(reading => reading.EffectCount > 0))
        {
            for (int index = 0; index < baseline.FrontLines.Count; index++)
            {
                if (!lines[index].FromCardRule && lines[index].Status is not (GoldfishLineStatus.AiRead or GoldfishLineStatus.Approximate))
                {
                    lines[index] = baseline.FrontLines[index];
                }
            }

            card = card with { IsTargetedRemoval = false, TableInteraction = baseline.Interaction, WithoutNewRemoval = null };
        }
        var effects = new List<GoldfishCard.Effect>();
        var indexes = new List<int>();
        GoldfishCard.Tutor? search = card.Search;
        int? searchLine = card.SearchLineIndex;
        bool searchFromReading = card.SearchFromReading;
        if (searchFromReading && searchLine is int oldLine && replacements.ContainsKey(oldLine))
        {
            search = null;
            searchLine = null;
            searchFromReading = false;
        }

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

        card = card with
        {
            Lines = Array.AsReadOnly(lines),
            Effects = effects.AsReadOnly(),
            EffectLineIndexes = indexes.AsReadOnly(),
            Search = search,
            SearchLineIndex = searchLine,
            SearchFromReading = searchFromReading,
        };
        return card with { IsModelled = card.HasModelledRole || effects.Count > 0 };

        // Append the replacement effects and keep their line indexes aligned.
        void AddReading(int index)
        {
            GoldfishReading reading = replacements[index];
            lines[index] = lines[index] with
            {
                Status = shipped ? GoldfishLineStatus.Read
                    : reading.Outcome == GoldfishReadingOutcome.Approximate ? GoldfishLineStatus.Approximate : GoldfishLineStatus.AiRead,
                FromCardRule = shipped,
                ApproximationReason = reading.Reason,
            };
            if (reading.Search is not null)
            {
                search = reading.Search with { MinimumCharge = lines[index].MinimumCharge };
                searchLine = index;
                searchFromReading = true;
            }

            IReadOnlyList<GoldfishCard.Effect> newEffects = reading.Effects;
            effects.AddRange(newEffects.Select(effect => effect with { MinimumCharge = lines[index].MinimumCharge }));
            indexes.AddRange(Enumerable.Repeat(index, newEffects.Count));
        }
    }
}
