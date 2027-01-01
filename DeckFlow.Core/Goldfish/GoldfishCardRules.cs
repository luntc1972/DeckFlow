using System.Security.Cryptography;
using System.Text;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCardRuleReader;

namespace DeckFlow.Core.Goldfish;

/// <summary>An immutable selection of printed card rules, pinned when the command starts.</summary>
public sealed class GoldfishCardRules
{
    private readonly Dictionary<string, Definition> _cards;

    private GoldfishCardRules(Dictionary<string, Definition> cards)
    {
        _cards = cards;
        var ordered = cards.Values.OrderBy(d => d.Card, StringComparer.Ordinal).ToArray();
        LocalCardNames = Array.AsReadOnly(ordered.Where(d => d.Local).Select(d => d.Card).ToArray());
        string digests = GoldfishRuleOwnership.PrefixDigest + string.Concat(ordered.Select(d => d.Digest));
        Hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(digests)));
    }

    /// <summary>The curated cards embedded in this build.</summary>
    public static GoldfishCardRules Default { get; } = Read(null);

    /// <summary>The stable digest of all effective documents, independent of paths and object property order.</summary>
    public string Hash { get; }

    /// <summary>Exact names requiring Oracle validation, including cards disabled locally.</summary>
    public IReadOnlyList<string> LocalCardNames { get; }

    /// <summary>Loads the selected directory once and replaces bundled definitions by exact name.</summary>
    public static GoldfishCardRules Load(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        if (!Directory.Exists(folder))
        {
            throw new InvalidDataException($"{folder} — card rules directory does not exist or cannot be read.");
        }

        return Read(folder);
    }

    private static GoldfishCardRules Read(string? folder)
    {
        var cards = new Dictionary<string, Definition>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        if (folder is null)
        {
            var assembly = typeof(GoldfishCardRules).Assembly;
            foreach (string resource in assembly.GetManifestResourceNames().Order(StringComparer.Ordinal))
            {
                const string Prefix = "DeckFlow.Core.Goldfish.CardRules.";
                if (resource.StartsWith(Prefix, StringComparison.Ordinal) && resource.EndsWith(".json", StringComparison.Ordinal))
                {
                    using var stream = assembly.GetManifestResourceStream(resource)!;
                    Add(resource[Prefix.Length..], stream);
                }
            }
        }
        else
        {
            foreach (string path in Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal))
            {
                using var stream = File.OpenRead(path);
                Add(path, stream);
            }

            foreach (var bundled in Default._cards.Values)
            {
                if (!cards.TryAdd(bundled.Card, bundled))
                {
                    var replacement = cards[bundled.Card];
                    if (replacement.Card != bundled.Card)
                    {
                        errors.Add($"{replacement.Path} card — expected exact name {bundled.Card}.");
                    }

                    if (replacement.Enabled)
                    {
                        if (bundled.LandEntry is not null && replacement.LandEntry is null)
                        {
                            errors.Add($"{replacement.Path} landEntry — disable the whole card or retain its land entry condition.");
                        }
                        foreach (var old in bundled.Rules.Where(r => !replacement.Rules.Any(n => n.Line == r.Line)))
                        {
                            errors.Add($"{replacement.Path} rules — partial override removes \"{old.Line}\". Disable the whole card or retain this line.");
                        }
                    }
                }
            }
        }

        if (errors.Count != 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        }

        return new GoldfishCardRules(cards);

        void Add(string path, Stream stream)
        {
            var definition = new GoldfishCardRuleReader(path, errors).Read(stream, folder is not null);
            if (definition is not null && !cards.TryAdd(definition.Card, definition))
            {
                errors.Add($"{path} card — duplicate card {definition.Card} in {cards[definition.Card].Path}.");
            }
        }
    }

    /// <summary>Validates every local definition against the resolved Oracle pool before simulation.</summary>
    public void Validate(IEnumerable<DeckCardEntry> entries)
    {
        var selected = entries.Where(e => _cards.TryGetValue(e.Card.Name, out var d) && d.Local).ToArray();
        foreach (string name in LocalCardNames)
        {
            if (!selected.Any(e => e.Card.Name == name))
            {
                throw new InvalidDataException($"{_cards[name].Path} card — no exact Oracle match for {name}.");
            }
        }

        if (selected.Length > 0)
        {
            GoldfishCardProfiler.ProfileCards(selected, this);
        }
    }

    internal void CheckIdentities(IEnumerable<DeckCardEntry> entries)
    {
        var seen = new Dictionary<string, ScryfallCardData>();
        foreach (var entry in entries)
        {
            var card = entry.Card;
            if (!_cards.TryGetValue(card.Name, out var definition))
            {
                continue;
            }

            if (card.Name != definition.Card && definition.Local)
            {
                throw new InvalidDataException($"{definition.Path} card — expected exact Oracle name {card.Name}.");
            }

            if (seen.TryGetValue(card.Name, out var prior)
                && (prior.OracleId != card.OracleId || prior.OracleText != card.OracleText
                    || prior.TypeLine != card.TypeLine || !(prior.CardFaces ?? []).SequenceEqual(card.CardFaces ?? [])))
            {
                throw new InvalidDataException($"{definition.Path} card — ambiguous Oracle identity for {card.Name}.");
            }
            seen[card.Name] = card;
        }
    }

    // A bundled token definition owns exactly one complete printed ability, including the quoted
    // sizing clause. A local definition cannot use a shortened prefix to displace a native effect.
    private static GoldfishCardRule? BundledToken(string name) =>
        Default._cards.TryGetValue(name, out var definition) && definition.Card == name
            ? definition.Rules.FirstOrDefault(rule => rule.Actions[0].Token.HasValue)
            : null;

    // Suppress generic 0/0 parsing only for a complete, known sizing ability. The
    // source may be local and need not use the same subject as a bundled card.
    internal GoldfishCardRule? TokenTemplate(string name)
    {
        if (BundledToken(name) is { } bundled)
        {
            return bundled;
        }

        return _cards.TryGetValue(name, out var local) && local.Card == name && local.Enabled
            ? local.Rules.FirstOrDefault(rule => rule.Actions[0].Token is { } kind && TemplateKind(name, rule.Line) == kind)
            : null;
    }

    private static GoldfishScalingToken? TemplateKind(string name, string line)
    {
        int end = line.IndexOf(", create ", StringComparison.Ordinal);
        if (end <= 5 || !line.StartsWith("When ", StringComparison.Ordinal)
            || !GoldfishOracle.IsSelfEntry(line[5..end], name.Split(" // ")[0]))
        {
            return null;
        }

        return line[(end + 2)..] switch
        {
            "create a 0/0 colorless Construct artifact creature token with \"This token gets +1/+1 for each artifact you control.\"" => GoldfishScalingToken.Construct,
            "create a white Gnome Soldier artifact creature token with \"This token's power and toughness are each equal to the number of artifacts and/or creatures you control.\"" => GoldfishScalingToken.GnomeSoldier,
            _ => null,
        };
    }

    // Preserve the former name-based abilities of hand-built fixtures without Oracle text.
    // Printed cards and local definitions always require the exact ability line.
    internal GoldfishCard BindSparseRules(GoldfishCard card)
    {
        if (card.OracleText.Length != 0 || card.Lines.Count != 0 || card.Rules.Count != 0
            || !_cards.TryGetValue(card.Name, out var definition) || definition.Local
            || definition.Card != card.Name || !definition.Enabled)
        {
            return card;
        }

        var migrated = definition.Rules.Where(rule => rule.Actions[0].Token.HasValue
            || rule.Actions.Any(action => action.Action is GoldfishOperation.AddPowerPerArtifact or GoldfishOperation.AddSourceCounters)
            || rule.When is GoldfishRuleEvent.ManaAbility or GoldfishRuleEvent.CastOrCopyInstantOrSorcery
                or GoldfishRuleEvent.OpponentSearchesLibrary or GoldfishRuleEvent.OpponentDrawsSecondCard or GoldfishRuleEvent.CreatureDealsCombatDamageToYou
            || (rule.When == GoldfishRuleEvent.OpponentCastsSpell && rule.Actions[0].Action != GoldfishOperation.DrawUnlessPaid))
            .Select(rule => GoldfishStation.TryTier(rule.Line, out int tier, out _)
                ? rule with { MinimumCharge = tier } : rule)
            .ToArray();
        return migrated.Length == 0 ? card : card with { Rules = Array.AsReadOnly(migrated) };
    }

    internal GoldfishLandEntry? LandEntry(string name) =>
        _cards.TryGetValue(name, out var definition) && definition.Card == name && definition.Enabled
            ? definition.LandEntry : null;

    internal GoldfishCard Bind(GoldfishCard card, int frontCount, string frontOracle)
    {
        if (!_cards.TryGetValue(card.Name, out var definition) || definition.Card != card.Name || !definition.Enabled)
        {
            return card;
        }

        if (definition.LandEntry is not null)
        {
            if (!card.HasLandFace && !card.IsLand)
            {
                if (definition.Local)
                {
                    throw new InvalidDataException($"{definition.Path} landEntry — {card.Name} has no land face.");
                }
                return card;
            }
            return card with
            {
                IsModelled = true,
                SimulationNote = card.SimulationNote is { } native ? $"{native} {definition.Note}" : definition.Note,
            };
        }

        var rules = new List<GoldfishCardRule>();
        bool emittedEffect = false;
        var lines = card.Lines.ToArray();
        var baseline = card.WithoutNewRemoval?.FrontLines.ToArray();
        for (int i = 0; i < definition.Rules.Length; i++)
        {
            var rule = definition.Rules[i];
            // The ordinary parser strips granted text inside quotation marks. Keep its coverage
            // checks, but require the complete printed line before assigning a token rule.
            bool token = rule.Actions[0].Token.HasValue;
            string key = token ? GoldfishCardProfiler.RuleLine(rule.Line) : rule.Line;
            bool printed = !token || frontOracle.Split('\n').Any(raw => GoldfishReadingReader.NormalizeLine(raw) == rule.Line);
            int[] matches = printed ? Enumerable.Range(0, frontCount)
                .Where(index => (token ? GoldfishCardProfiler.RuleLine(lines[index].Text)
                    : GoldfishReadingReader.NormalizeLine(lines[index].Text)) == key).ToArray() : [];
            if (matches.Length != 1)
            {
                if (!definition.Local)
                {
                    continue;
                }

                throw Invalid($"expected exactly one front-face Oracle line, found {matches.Length}");
            }

            int index = matches[0];
            var line = lines[index];
            if (card.IsLand || !card.IsPermanent)
            {
                throw Invalid("only nonland permanents are supported");
            }
            if (rule.When == GoldfishRuleEvent.OpponentCastsSpell && rule.Actions[0].SourcePower && !card.IsCreature)
            {
                throw new InvalidDataException($"{definition.Path} rules[{i}].do[0].cost — {card.Name}: sourcePower requires a creature.");
            }
            for (int j = 0; j < rule.Actions.Count; j++)
            {
                var counter = rule.Actions[j].Counter;
                bool supported = counter switch
                {
                    GoldfishSourceCounter.Power => card.IsCreature,
                    GoldfishSourceCounter.Charge => card.Types.HasFlag(GoldfishCard.CardType.Artifact),
                    GoldfishSourceCounter.Loyalty => card.IsPlaneswalker,
                    _ => true,
                };
                if (!supported)
                {
                    throw new InvalidDataException($"{definition.Path} rules[{i}].do[{j}].counter — {card.Name} cannot receive {counter} counters in this model.");
                }
            }
            if (TemplateKind(card.Name, rule.Line) is { } expected && rule.Actions[0].Token != expected)
            {
                throw Invalid("action does not match the printed scaling token");
            }
            if (GoldfishRuleOwnership.HasExclusiveModel(card))
            {
                throw Invalid("existing native model owns this card");
            }
            if (GoldfishRuleOwnership.OwnsNativeLine(card, rule.Line))
            {
                throw Invalid("existing native ability owns this line");
            }
            // A recognized Station tier is metadata, not an owner of the trigger body.
            bool Unclaimed(GoldfishOracleLine candidate) => candidate.Status == GoldfishLineStatus.Unread
                || (rule.When == GoldfishRuleEvent.CastSpell && candidate.OnlyTierRead);
            if (!Unclaimed(line)
                || (baseline is not null && !Unclaimed(baseline[index]))
                || card.EffectLineIndexes.Contains(index) || card.Search is not null
                || card.LandsToBattlefield != 0 || card.LandsToHand != 0 || card.SearchesXLands
                || card.SearchedLandTypes != default)
            {
                throw Invalid("existing generic effect, search or land-ramp owner, or line is not wholly unread");
            }

            if (rule.Actions[0] is { Action: GoldfishOperation.ShippedEffect, Effect: { } effect })
            {
                // Keep a single runtime owner. The existing cost and resolution paths read Effects.
                card = card with
                {
                    Effects = [.. card.Effects, effect with { MinimumCharge = line.MinimumCharge }],
                    EffectLineIndexes = [.. card.EffectLineIndexes, index],
                };
                emittedEffect = true;
            }
            else
            {
                rules.Add(rule with { MinimumCharge = line.MinimumCharge });
            }

            string text = token ? rule.Line : line.Text;
            lines[index] = line with { Text = text, Status = GoldfishLineStatus.Read };
            if (baseline is not null)
            {
                baseline[index] = baseline[index] with { Text = text, Status = GoldfishLineStatus.Read };
            }

            InvalidDataException Invalid(string why) =>
                new($"{definition.Path} rules[{i}].line — {card.Name}: {why} (\"{rule.Line}\").");
        }

        return rules.Count == 0 && !emittedEffect ? card : card with
        {
            IsModelled = true,
            SimulationNote = card.SimulationNote is { } note ? $"{note} {definition.Note}" : definition.Note,
            Rules = rules.AsReadOnly(),
            Lines = Array.AsReadOnly(lines),
            WithoutNewRemoval = card.WithoutNewRemoval is { } old
                ? (old.Interaction, Array.AsReadOnly(baseline!)) : null,
        };
    }

    /// <summary>Describes the effective owners, overrides and exact Oracle lines for a prepared deck.</summary>
    public IReadOnlyList<string> Describe(GoldfishDeck deck)
    {
        var result = new List<string>();
        var cards = deck.Commanders.Concat(deck.Library).DistinctBy(c => c.Name).ToDictionary(c => c.Name);
        foreach (var d in _cards.Values.OrderBy(d => d.Card, StringComparer.Ordinal))
        {
            bool replaces = d.Local && Default._cards.ContainsKey(d.Card);
            string owner = $"{d.Card} ({(replaces ? "override" : d.Local ? "local" : "bundled")} {d.Path})";
            if (!d.Enabled)
            {
                result.Add($"{owner} disabled");
                if (replaces)
                {
                    result.AddRange(Default._cards[d.Card].Rules.Select(r => $"{owner} removed {r.Line}"));
                }
                continue;
            }

            if (!cards.TryGetValue(d.Card, out var card))
            {
                if (d.Local)
                {
                    result.Add($"{owner} skipped, outside this deck");
                }
                continue;
            }

            if (d.LandEntry is { } entry)
            {
                result.Add($"{owner} landEntry {GoldfishCardRuleReader.RuleName(entry.Condition)}");
            }

            foreach (var rule in d.Rules)
            {
                var bound = card.Rules.FirstOrDefault(r => r.Line == rule.Line);
                if (rule.Actions[0].Action == GoldfishOperation.ShippedEffect)
                {
                    foreach (int index in card.EffectLineIndexes)
                    {
                        if (index >= 0 && GoldfishReadingReader.NormalizeLine(card.Lines[index].Text) == rule.Line)
                        {
                            bound = rule with { MinimumCharge = card.Lines[index].MinimumCharge };
                            break;
                        }
                    }
                }
                string modes = rule.When is GoldfishRuleEvent.OpponentCastsSpell
                    or GoldfishRuleEvent.OpponentSearchesLibrary or GoldfishRuleEvent.OpponentDrawsSecondCard or GoldfishRuleEvent.CreatureDealsCombatDamageToYou
                    || (rule.When == GoldfishRuleEvent.CastSpell && rule.Controller == "opponent") ? "table only" : "solo and table";
                string status = bound is null ? "unsupported, skipped"
                    : $"matched {RuleName(bound.When)}, minimum charge {bound.MinimumCharge}, {modes}";
                result.Add($"{owner} {status}, Oracle {card.ComputeOracleHash()} — {rule.Line}");
                if (d.Local && bound is not null)
                {
                    result.AddRange(bound.SearchDiagnostics(owner, deck.Library));
                }
            }
        }

        return result.AsReadOnly();
    }
}
