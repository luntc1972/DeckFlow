using System.Security.Cryptography;
using System.Text;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCardRuleReader;
using ManaColor = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;

namespace DeckFlow.Core.Goldfish;

/// <summary>An immutable selection of printed card rules, pinned when the command starts.</summary>
public sealed partial class GoldfishCardRules
{
    private readonly Definition _stackAbilities;
    internal GoldfishCardStackAbilities StackAbilities => _stackAbilities.StackAbilities!;
    private readonly Definition _comboPolicy;
    private readonly Dictionary<string, Definition> _cards;
    private readonly Dictionary<string, Definition> _fetchTemplates;
    private readonly Dictionary<string, ArtifactManaGrant> _artifactManaTemplates;
    private readonly Dictionary<string, OracleClause> _sharedClauses;
    private readonly Dictionary<string, GoldfishPrintedAbility> _resourceTemplates;
    private readonly Dictionary<string, GoldfishCastingRestrictions.Rule> _castingTemplates;
    private readonly Dictionary<string, GoldfishTargetProfile> _targetTemplates;
    private readonly GoldfishScalingTokenTemplates _scalingTemplates;

    private GoldfishCardRules(Dictionary<string, Definition> cards, Dictionary<string, Definition> fetchTemplates,
        GoldfishScalingTokenTemplates scalingTemplates, Definition comboPolicy, Definition stackAbilities)
    {
        _stackAbilities = stackAbilities;
        _comboPolicy = comboPolicy;
        _scalingTemplates = scalingTemplates;
        _cards = cards;
        _fetchTemplates = fetchTemplates;
        // Local overrides only affect their named card. Identical wording elsewhere keeps its bundled meaning.
        _artifactManaTemplates = cards.Values.Any(d => d.Local) ? Default._artifactManaTemplates
            : cards.Values.Where(d => d is { Enabled: true, ArtifactMana.Shared: true })
                .Select(d => d.ArtifactMana!).ToDictionary(grant => grant.Line, StringComparer.Ordinal);
        _resourceTemplates = cards.Values.Any(d => d.Local) ? Default._resourceTemplates
            : cards.Values.Where(d => d.Enabled && d.PrintedAbilities is not null).SelectMany(d => d.PrintedAbilities!)
                .Where(a => a.ShareResource).ToDictionary(a => a.Line, StringComparer.Ordinal);
        _targetTemplates = cards.Values.Any(d => d.Local) ? Default._targetTemplates
            : cards.Values.Where(d => d.Enabled && d.TargetedSpell is not null)
                .Select(d => d.TargetedSpell!).ToDictionary(rule => rule.Text, StringComparer.Ordinal);
        _castingTemplates = cards.Values.Any(d => d.Local) ? Default._castingTemplates
            : cards.Values.Where(d => d.Enabled && d.CastingRestriction is not null)
                .Select(d => d.CastingRestriction!).ToDictionary(rule => rule.Line, StringComparer.Ordinal);
        _sharedClauses = cards.Values.Any(d => d.Local) ? Default._sharedClauses
            : cards.Values.Where(d => d.Clause?.Shared == true && d.Enabled)
                .ToDictionary(d => d.Clause!.Text, d => d.Clause!, StringComparer.OrdinalIgnoreCase);
        var ordered = cards.Values.OrderBy(d => d.Card, StringComparer.Ordinal).ToArray();
        LocalCardNames = Array.AsReadOnly(ordered.Where(d => d.Local).Select(d => d.Card).ToArray());
        // Unnamed documents sort before named ones. Use the matching text to order multiple templates.
        string digests = GoldfishScalingToken.Digest + comboPolicy.Digest + stackAbilities.Digest
            + string.Concat(fetchTemplates.Values.OrderBy(d => d.LandText, StringComparer.Ordinal).Select(d => d.Digest))
            + string.Concat(ordered.Select(d => d.Digest));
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

    private static string ActivationKey(GoldfishPrintedAbility ability) =>
        ability.Effect.Kind == GoldfishCard.EffectKind.ShuffleExile ? "shuffleExile" : "activation";

    internal GoldfishCard BindCoinTransform(ScryfallCardData raw, GoldfishCard card)
    {
        if (!_cards.TryGetValue(card.Name, out var rule) || !rule.Enabled || rule.CoinTransform is not { } coin)
        {
            return card;
        }
        if (rule.Card == card.Name && coin.Bind(raw, card) is { } bound)
        {
            return bound with { IsModelled = true, SimulationNote = rule.Note };
        }
        if (rule.Local)
        {
            throw new InvalidDataException($"{rule.Path} coinTransform — expected a matching legendary creature and planeswalker.");
        }
        return card;
    }

    internal GoldfishCard BindAttackTransform(ScryfallCardData raw, GoldfishCard card)
    {
        if (!_cards.TryGetValue(card.Name, out var rule) || !rule.Enabled || rule.AttackTransform is not { } transform)
        {
            return card;
        }
        if (rule.Card == card.Name
            && transform.Bind(raw, card) is { } bound)
        {
            return bound with { SimulationNote = rule.Note, IsModelled = true };
        }
        if (rule.Local)
        {
            throw new InvalidDataException($"{rule.Path} attackTransform — expected matching printed creature faces.");
        }
        return card;
    }

    internal GoldfishUntapLoop? UntapLoop(GoldfishCard card) =>
        _cards.TryGetValue(card.Name, out var d) && d.Card == card.Name && d.Enabled
            && d.UntapLoop is { } loop && loop.Matches(card) ? loop : null;

    internal GoldfishComboPolicy ComboPolicy => _comboPolicy.ComboPolicy!;

    private static GoldfishCardRules Read(string? folder)
    {
        Definition? stackAbilities = folder is null ? null : Default._stackAbilities;
        Definition? comboPolicy = folder is null ? null : Default._comboPolicy;
        var cards = new Dictionary<string, Definition>(StringComparer.OrdinalIgnoreCase);
        var templates = folder is null ? new Dictionary<string, Definition>(StringComparer.OrdinalIgnoreCase) : Default._fetchTemplates;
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

            // The bundled JSON supplies complete instructions for actions with a fixed policy.
            foreach (var local in cards.Values)
            {
                foreach (var rule in local.Rules)
                {
                    if (rule.Actions.Any(a => a.Action is GoldfishOperation.CopyNextSpell or GoldfishOperation.BottomAndDraw
                        or GoldfishOperation.Mill)
                        && !Default._cards.Values.Any(d => d.Rules.Any(template =>
                            template.Line == rule.Line && template.When == rule.When && template.Actions.SequenceEqual(rule.Actions))))
                    {
                        errors.Add($"{local.Path} rules — expected the matching complete spell instruction and its single action.");
                    }
                }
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
                        if (bundled.Rules.Any(rule => rule.Flashback is not null && !replacement.Rules.Any(candidate =>
                            candidate.Line == rule.Line && candidate.Flashback == rule.Flashback && candidate.Actions.SequenceEqual(rule.Actions))))
                        {
                            errors.Add($"{replacement.Path} flashback — keep the complete printed rule or disable the card.");
                        }
                        if (bundled.CoinTransform is { } coin && (replacement.CoinTransform is not { } nextCoin
                            || !coin.Matches(nextCoin)))
                        {
                            errors.Add($"{replacement.Path} coinTransform — retain both printed faces or disable the card.");
                        }
                        if (bundled.AttackTransform is { } original && (replacement.AttackTransform is not { } nextTransform
                            || !original.SameFaces(nextTransform)))
                        {
                            errors.Add($"{replacement.Path} attackTransform — keep both printed faces or disable the card.");
                        }
                        if (bundled.UntapLoop is { } oldLoop && (replacement.UntapLoop is not { } nextLoop
                            || oldLoop.Requires != nextLoop.Requires || oldLoop.SkipsUntap != nextLoop.SkipsUntap
                            || !oldLoop.Abilities.SequenceEqual(nextLoop.Abilities)))
                        {
                            errors.Add($"{replacement.Path} untapLoop — keep all printed abilities or disable the card.");
                        }
                        if (bundled.Reanimation is { } returnRule && replacement.Reanimation != returnRule)
                        {
                            errors.Add($"{replacement.Path} reanimation — disable the card or preserve its printed instructions.");
                        }
                        if (bundled.SpellMode is not null && replacement.SpellMode is null)
                        {
                            errors.Add($"{replacement.Path} spellMode — disable the whole card or retain its spell mode.");
                        }
                        if (bundled.Activation is { } priorActivation && replacement.Activation?.Line != priorActivation.Line)
                        {
                            errors.Add($"{replacement.Path} {ActivationKey(priorActivation)} — keep the complete printed ability or disable the card.");
                        }
                        if (bundled.SpellResponse is { } response && !response.SameInstructions(replacement.SpellResponse))
                        {
                            errors.Add($"{replacement.Path} spellResponse — keep the complete printed instructions or disable the card.");
                        }
                        if (bundled.CounterTransform is { } transform && replacement.CounterTransform != transform)
                        {
                            errors.Add($"{replacement.Path} counterTransform — keep both printed faces or disable the card.");
                        }
                        if (bundled.Storm is { } storm && replacement.Storm != storm)
                        {
                            errors.Add($"{replacement.Path} storm — keep the printed keyword and effect or disable the card.");
                        }
                        if (bundled.SubtypeSweep is { } group && replacement.SubtypeSweep != group)
                        {
                            errors.Add($"{replacement.Path} subtypeSweep — retain both printed modes or disable the card.");
                        }
                        if (bundled.VariableSweep is { } sweep && (replacement.VariableSweep is not { } nextSweep
                            || sweep != (nextSweep with { MaxX = sweep.MaxX })))
                        {
                            errors.Add($"{replacement.Path} variableSweep — keep the printed additional cost and effect or disable the card.");
                        }
                        if (bundled.CounterDamage is not null && replacement.CounterDamage != bundled.CounterDamage)
                        {
                            errors.Add($"{replacement.Path} counterDamage — keep the counter costs or disable the card.");
                        }
                        if (bundled.TargetedSpell is { } targetRule && replacement.TargetedSpell != targetRule)
                        {
                            errors.Add($"{replacement.Path} targetedSpell — keep the targeting rule or disable the card.");
                        }
                        if (bundled.Counterspell is { } counter && replacement.Counterspell != counter)
                        {
                            errors.Add($"{replacement.Path} counterspell — keep the printed instructions or disable the card.");
                        }
                        if (bundled.CastingRestriction is { } lockRule && replacement.CastingRestriction != lockRule)
                        {
                            errors.Add($"{replacement.Path} castingRestriction — keep the printed restriction or disable the card.");
                        }
                        if (bundled.Loyalty is { } modes
                            && modes.Any(old => replacement.Loyalty?.Any(next => next.Line == old.Line) != true))
                        {
                            errors.Add($"{replacement.Path} loyalty — disable the whole card or retain every loyalty ability.");
                        }
                        if (bundled.PrintedAbilities is { } printed
                            && printed.Any(old => replacement.PrintedAbilities?.Any(next => next.Line == old.Line) != true))
                        {
                            errors.Add($"{replacement.Path} abilities — disable the whole card or retain every printed ability.");
                        }
                        if (bundled.Clause is { } priorClause && (replacement.Clause is not { } next || priorClause.Timing != next.Timing
                            || !priorClause.Text.Equals(next.Text, StringComparison.OrdinalIgnoreCase)))
                        {
                            errors.Add($"{replacement.Path} clause — disable the whole card or retain the original instruction and timing.");
                        }
                        if (bundled.Ritual is not null && replacement.Ritual is null)
                        {
                            errors.Add($"{replacement.Path} ritual — disable the whole card or retain its ritual.");
                        }
                        if (bundled.ArtifactMana is not null && replacement.ArtifactMana is null)
                        {
                            errors.Add($"{replacement.Path} artifactMana — disable the whole card or retain its artifact tap ability.");
                        }
                        if (bundled.RestrictedMana is not null && replacement.RestrictedMana is null)
                        {
                            errors.Add($"{replacement.Path} restrictedMana — disable the whole card or retain its restricted tap.");
                        }
                        if (bundled.ChargeMana && !replacement.ChargeMana)
                        {
                            errors.Add($"{replacement.Path} chargeMana — disable the whole card or retain its charge ability.");
                        }
                        if (bundled.ConditionalMana is not null && replacement.ConditionalMana is null)
                        {
                            errors.Add($"{replacement.Path} conditionalMana — disable the whole card or retain its conditional mana ability.");
                        }
                        if (bundled.DamageManaColors != ManaColor.None && replacement.DamageManaColors == ManaColor.None)
                        {
                            errors.Add($"{replacement.Path} manaModes — disable the whole card or retain its mana modes.");
                        }
                        if (bundled.LandChannel is not null && replacement.LandChannel is null)
                        {
                            errors.Add($"{replacement.Path} landChannel — disable the whole card or retain its channel ability.");
                        }
                        if (bundled.Saga is not null && replacement.Saga is null)
                        {
                            errors.Add($"{replacement.Path} saga — disable the whole card or retain its chapters.");
                        }
                        if (bundled.LandActivation is not null && replacement.LandActivation is null)
                        {
                            errors.Add($"{replacement.Path} landActivation — disable the whole card or retain its activated ability.");
                        }
                        if (bundled.LandUpkeep is not null && replacement.LandUpkeep is null)
                        {
                            errors.Add($"{replacement.Path} landUpkeep — disable the whole card or retain its upkeep trigger.");
                        }
                        if (bundled.LandFetch is not null && replacement.LandFetch is null)
                        {
                            errors.Add($"{replacement.Path} landFetch — disable the whole card or retain its fetch ability.");
                        }
                        if (bundled.LandTrigger is not null && replacement.LandTrigger is null)
                        {
                            errors.Add($"{replacement.Path} landTrigger — disable the whole card or retain its land trigger.");
                        }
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

        // Saga chapters can precede their token templates in resource order. Resolve the
        // dependency only once all bundled definitions are available, before publishing Default.
        var scalingTemplates = folder is null
            ? new GoldfishScalingTokenTemplates(cards.Values, errors)
            : Default._scalingTemplates;
        var castingLines = new HashSet<string>(StringComparer.Ordinal);
        var targetTexts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in cards.Values)
        {
            if (definition.Local && definition.UntapLoop is { OtherLines.Length: > 0 } loop
                && !Default._cards.Values.Any(d => d.UntapLoop is { } template && loop.Requires == template.Requires
                    && loop.OtherLines.SequenceEqual(template.OtherLines)))
            {
                errors.Add($"{definition.Path} untapLoop.otherLines — expected exact bundled ancillary lines for this source type.");
            }
            if (definition.Local && definition.Reanimation is { } reanimation
                && !Default._cards.Values.Any(d => d.Reanimation == reanimation))
            {
                errors.Add($"{definition.Path} reanimation — expected a bundled combination of printed text and behavior.");
            }
            if (definition.Local && definition.SpellMode is { HasCastingChoice: true } choice
                && !Default._cards.Values.Any(d => d.SpellMode is { } template && choice.MatchesTemplate(definition.Card, d.Card, template)))
            {
                errors.Add($"{definition.Path} spellMode — expected a supported printed cost and effect.");
            }
            if (definition.Local && definition.SpellMode is { Action: GoldfishSpellAction.DamageOthersByPower } damage
                && !Default._cards.Values.Any(d => d.SpellMode is { } shipped && shipped.Action == damage.Action
                    && shipped.Lines.SequenceEqual(damage.Lines)))
            {
                errors.Add($"{definition.Path} spellMode.lines — expected an exact bundled creature damage instruction.");
            }
            if (definition.Local && definition.Counterspell?.Gift is { } gift
                && !Default._cards.Values.Any(d => d.Counterspell?.Gift == gift))
            {
                errors.Add($"{definition.Path} counterspell.gift — expected the exact bundled declined gift.");
            }
            if (definition.TargetedSpell is { } target)
            {
                if (definition.Local && Default._targetTemplates.GetValueOrDefault(target.Text) != target)
                {
                    errors.Add($"{definition.Path} targetedSpell — expected an exact shared instruction and matching behavior.");
                }
                if (folder is null && !targetTexts.Add(target.Text))
                {
                    errors.Add($"{definition.Path} targetedSpell — duplicate shared text.");
                }
            }
            if (definition.Local && definition.Loyalty is { } loyalty)
            {
                foreach (var mode in loyalty.Where(m => m.TeamCounters
                    || m.Kind is GoldfishLoyaltyMode.Action.SurveilToHand or GoldfishLoyaltyMode.Action.CopyNextInstantOrSorcery))
                {
                    string body = mode.Line[(mode.Line.IndexOf(':') + 1)..];
                    if (!Default._cards.Values.Any(d => d.Loyalty?.Any(m => m.Kind == mode.Kind && m.TeamCounters == mode.TeamCounters
                        && m.Line[(m.Line.IndexOf(':') + 1)..] == body) == true))
                    {
                        errors.Add($"{definition.Path} loyalty — expected an exact bundled instruction for the linked effect.");
                    }
                }
            }
            if (definition.CastingRestriction is { } restriction)
            {
                if (definition.Local && Default._castingTemplates.GetValueOrDefault(restriction.Line) != restriction)
                {
                    errors.Add($"{definition.Path} castingRestriction — expected the exact printed instruction and its matching behavior.");
                }
                if (folder is null && !castingLines.Add(restriction.Line))
                {
                    errors.Add($"{definition.Path} castingRestriction — duplicate shared line.");
                }
            }
            if (definition.Saga is not null && (folder is null || definition.Local))
            {
                ValidateSagaGrants(definition.Path, definition.Saga, scalingTemplates, errors);
            }
        }

        if (errors.Count != 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        }

        return new GoldfishCardRules(cards, templates, scalingTemplates,
            comboPolicy ?? throw new InvalidDataException("Missing bundled combo resolution policy."),
            stackAbilities ?? throw new InvalidDataException("Missing bundled stack instructions."));

        void Add(string path, Stream stream)
        {
            var definition = new GoldfishCardRuleReader(path, errors).Read(stream, folder is not null);
            if (definition?.StackAbilities is not null)
            {
                if (stackAbilities is not null)
                {
                    errors.Add($"{path} stackAbilities — duplicate templates in {stackAbilities.Path}.");
                }
                stackAbilities = definition;
                return;
            }
            if (definition?.ComboPolicy is not null)
            {
                if (comboPolicy is not null)
                {
                    errors.Add($"{path} resolveIndividually — duplicate combo policy in {comboPolicy.Path}.");
                }
                comboPolicy = definition;
                return;
            }
            if (definition?.LandText is { } text)
            {
                if (!templates.TryAdd(text, definition))
                {
                    errors.Add($"{path} landText — duplicate fetch template in {templates[text].Path}.");
                }
                return;
            }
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
            ? definition.Rules.FirstOrDefault(rule => rule.Actions[0].Token is not null)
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
            ? local.Rules.FirstOrDefault(rule => rule.Actions[0].Token is { } kind && _scalingTemplates.Kind(name, rule.Line) == kind)
            : null;
    }

    // A temporary grant to the entrant is never a persistent shield for this card's controller.
    internal bool GrantsAttackerProtection(string name, string line)
    {
        if (!_cards.TryGetValue(name, out var selected) || selected.Card != name)
        {
            return false;
        }

        bool Match(Definition? definition) => definition?.Rules.Any(rule =>
            rule.When == GoldfishRuleEvent.NonSubtypeAttacks && rule.Line == GoldfishReadingReader.NormalizeLine(line)) == true;
        return Match(selected) || (selected.Local && Match(Default._cards.GetValueOrDefault(name)));
    }

    // A disabled conditional ability still owns the restrictions on ProducedMana.
    internal bool HasConditionalManaDefinition(string name) =>
        _cards.TryGetValue(name, out var d) && d.Card == name
        && (d.ConditionalMana is not null || (!d.Enabled && Default._cards.GetValueOrDefault(name)?.ConditionalMana is not null));

    internal bool HasChargeOutputDefinition(string name) =>
        _cards.TryGetValue(name, out var d) && d.Card == name
        && (d.Enabled ? d : Default._cards.GetValueOrDefault(name))?.PrintedAbilities?
            .Any(ability => ability.Effect.Kind == GoldfishCard.EffectKind.ManaEqualToCharge) == true;

    internal bool HasSagaDefinition(string name) => _cards.TryGetValue(name, out var d) && d.Card == name && d.Saga is not null;

    // Preserve the former name-based abilities of hand-built fixtures without Oracle text.
    // Printed cards and local definitions always require the exact ability line.
    internal GoldfishCard BindSparseRules(GoldfishCard card)
    {
        if (card.Lines.Count == 0 && card.OracleText.Length != 0 && _cards.GetValueOrDefault(card.Name)?.Enabled != false)
        {
            if (card.IsCreature && card.OracleText == StackAbilities.FirstStrike && card.Effects.Count == 0)
            {
                return card with { Effects = [new GoldfishCard.Effect(GoldfishCard.EffectKind.FirstStrike, GoldfishCard.Trigger.Continuous, 1)] };
            }
            return StackAbilities.BindHexproof(card, card.OracleText, 0);
        }
        if (card.OracleText.Length != 0 || card.Lines.Count != 0 || card.Rules.Count != 0
            || !_cards.TryGetValue(card.Name, out var definition) || definition.Card != card.Name
            || definition.Loyalty is not null)
        {
            return card;
        }

        if (definition.Ritual is not null || (!definition.Enabled && Default._cards.GetValueOrDefault(card.Name)?.Ritual is not null))
        {
            return BindRitual(card, definition, sparse: true);
        }
        if (card.IsLand && (definition.Saga is not null || Default.HasSagaDefinition(card.Name)))
        {
            var saga = !definition.Local && definition.Enabled && definition.Saga is { Land: true } ? definition.Saga : null;
            return card with { LandMana = default, Saga = saga, IsSaga = saga is not null || card.IsSaga };
        }
        if (definition.Local || !definition.Enabled)
        {
            return card;
        }
        if (definition.PrintedAbilities is { } abilities
            && abilities.Any(a => a.Effect.Kind is GoldfishCard.EffectKind.EquippedHasteShroud or GoldfishCard.EffectKind.EquippedHasteHexproof)
            && card.IsPermanent && !card.IsCreature && (card.Types & GoldfishCard.CardType.Artifact) != 0 && card.Effects.Count == 0)
        {
            return card with { Effects = abilities.Select(a => a.Effect).ToArray() };
        }
        if (definition.PrintedAbilities is [var recovery] && recovery.Effect.Kind == GoldfishCard.EffectKind.GraveyardToHand
            && (card.Types & recovery.RequiredTypes) == recovery.RequiredTypes && card.Effects.All(effect => effect.ActivationCost is null))
        {
            return card with { Effects = [.. card.Effects, recovery.Effect] };
        }
        if (definition.LandUpkeep is { } upkeep && card.IsLand && card.Effects.Count == 0)
        {
            card = card with { Effects = [upkeep.Effect] };
        }
        if (definition.LandChannel is { } channel && card.IsLand && card.LandActivation is null
            && !card.Effects.Any(effect => effect.ActivationCost is not null))
        {
            return card with { LandChannel = channel };
        }
        if (definition.LandActivation is { } activation && card.IsLand && !card.Effects.Any(effect => effect.ActivationCost is not null))
        {
            return card with { LandActivation = activation };
        }
        if (definition.ChargeMana || definition.DamageManaColors != ManaColor.None)
        {
            return BindManaModes(card, definition);
        }

        // Responses and exchanges require exact profiled spells, even for fixtures.
        if (definition.Rules.Any(rule => rule.Actions.Any(action =>
            action.Action is GoldfishOperation.ProtectPermanents or GoldfishOperation.ExchangeHand)))
        {
            return card;
        }

        var migrated = definition.Rules.Where(rule => rule.Actions[0].Token is not null
            || rule.Actions.Any(action => action.Action is GoldfishOperation.AddPowerPerArtifact or GoldfishOperation.AddSourceCounters)
            || rule.When is GoldfishRuleEvent.ManaAbility or GoldfishRuleEvent.SpellResolution
                or GoldfishRuleEvent.CastOrCopyInstantOrSorcery
                or GoldfishRuleEvent.OpponentSearchesLibrary or GoldfishRuleEvent.OpponentDrawsSecondCard or GoldfishRuleEvent.CreatureDealsCombatDamageToYou
            || (rule.When == GoldfishRuleEvent.OpponentCastsSpell && rule.Actions[0].Action != GoldfishOperation.DrawUnlessPaid))
            .Select(rule => GoldfishStation.TryTier(rule.Line, out int tier, out _)
                ? rule with { MinimumCharge = tier } : rule)
            .ToArray();
        return migrated.Length == 0 ? card : card with { Rules = Array.AsReadOnly(migrated) };
    }

    private static GoldfishCard BindRitual(GoldfishCard card, Definition definition, bool sparse = false)
    {
        if (!definition.Enabled)
        {
            return card with { Ritual = null, RitualMana = default };
        }

        // Untyped fixture spells may rely on the bundled identity. Printed and local cards need a spell type.
        bool placeholder = sparse && !definition.Local && !card.IsPermanent && !card.IsLand && card.Types == default;
        if (!card.IsInstantOrSorcerySpell && !placeholder)
        {
            if (definition.Local)
            {
                throw new InvalidDataException($"{definition.Path} ritual — {card.Name} requires an instant or sorcery.");
            }
            return card;
        }
        return card with
        {
            Ritual = definition.Ritual,
            RitualMana = default,
            IsModelled = true,
            SimulationNote = definition.Note,
        };
    }

    private static GoldfishCard BindConditionalMana(GoldfishCard card, Definition definition,
        ConditionalManaAbility ability, int frontCount, string frontOracle)
    {
        string[] raw = frontOracle.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var covered = card.Lines.ToArray();
        int IndexOf(string line)
        {
            int index = Array.FindIndex(covered, 0, frontCount, item => item.Text == line);
            return index >= 0 && covered[index].Status == GoldfishLineStatus.Unread
                && !card.EffectLineIndexes.Contains(index) && raw.Count(item => item == line) == 1
                && covered.Take(frontCount).Count(item => item.Text == line) == 1 ? index : -1;
        }

        bool compatible = !card.IsLand && card.IsPermanent
            && card.PermanentMana.Amount == 0 && card.SacrificeMana.Amount == 0;
        int index = IndexOf(ability.Line);
        int alternative = IndexOf("{T}: Add {C}.");
        bool active = definition.Enabled && compatible && index >= 0 && (card.Types & ability.Requires) == ability.Requires
            && (ability.Alternative is not null) == (alternative >= 0)
            && raw.All(line => !line.Contains("{T}: Add ", StringComparison.Ordinal)
                || line == ability.Line || line == ability.Alternative);
        if (!active && definition.Enabled && definition.Local)
        {
            throw new InvalidDataException($"{definition.Path} conditionalMana — {card.Name} requires matching source types and unique unclaimed mana lines.");
        }

        // Preserve an independently printed colorless tap even when the colored option is disabled or stale.
        if (!active && (!compatible || alternative < 0))
        {
            return card;
        }
        if (active)
        {
            covered[index] = covered[index] with { Status = GoldfishLineStatus.Read };
        }
        if (alternative >= 0)
        {
            covered[alternative] = covered[alternative] with { Status = GoldfishLineStatus.Read };
        }
        var colors = alternative >= 0 ? ManaColor.Colorless : GoldfishMana.AnyColor;
        return card with
        {
            ConditionalMana = active ? ability.Condition : default,
            ManaArtifactThreshold = active ? ability.MinimumArtifacts : 0,
            PermanentMana = new GoldfishCard.Mana(colors, 1)
            {
                LegendaryColorChoice = active && ability.Condition == GoldfishCard.ManaCondition.LegendarySpell,
            },
            IsModelled = true,
            SimulationNote = active ? definition.Note : card.SimulationNote,
            Lines = Array.AsReadOnly(covered),
        };
    }

    private static GoldfishCard BindManaModes(GoldfishCard card, Definition definition) => card with
    {
        ChargeMana = definition.ChargeMana,
        PermanentMana = definition.ChargeMana ? default : new GoldfishCard.Mana(ManaColor.Colorless | definition.DamageManaColors, 1),
        DamageManaColors = definition.DamageManaColors,
        IsModelled = true,
        SimulationNote = definition.Note,
    };

    internal GoldfishLandEntry? LandEntry(GoldfishCard card)
    {
        if (!_cards.TryGetValue(card.Name, out var definition) || definition.Card != card.Name || !definition.Enabled)
        {
            return null;
        }
        var entry = definition.LandEntry;
        return !card.IsLand && entry is { Condition: GoldfishLandCondition.PayLife } && entry.Count != card.LandBackLifeCost
            ? null : entry;
    }

    internal OracleClause? NamedClause(string name, out bool disabled)
    {
        disabled = false;
        if (!_cards.TryGetValue(name, out var definition) || definition.Card != name)
        {
            return null;
        }
        if (!definition.Enabled)
        {
            disabled = true;
            return Default._cards.GetValueOrDefault(name)?.Clause;
        }
        return definition.Clause;
    }

    internal GoldfishTargetProfile? TargetProfile(string name, string frontOracle, GoldfishCard.CardType types,
        out bool ownsRemoval, out string? removalNote)
    {
        _cards.TryGetValue(name, out var definition);
        var declared = definition?.TargetedSpell;
        if (definition is { Enabled: false })
        {
            declared ??= Default._cards.GetValueOrDefault(name)?.TargetedSpell;
        }
        removalNote = null;
        ownsRemoval = declared?.Removal is not null;
        if (declared is null && types is not (GoldfishCard.CardType.Instant or GoldfishCard.CardType.Sorcery))
        {
            return null;
        }
        var normalized = GoldfishTargetProfile.Normalize(frontOracle);
        var rule = _targetTemplates.GetValueOrDefault(GoldfishTargetProfile.WithoutReminder(normalized));
        ownsRemoval |= rule?.Removal is not null;
        if (definition is { Enabled: false })
        {
            return null;
        }
        if (rule is not null && (rule.Type != types || !rule.MatchesText(normalized)))
        {
            rule = null;
        }
        if (definition is { Local: true } && declared is not null && rule != declared)
        {
            throw new InvalidDataException($"{definition.Path} targetedSpell — expected the exact spell type and text.");
        }
        if (declared?.Removal is not null && rule != declared)
        {
            return null;
        }
        if (rule?.Removal is not null && rule == declared)
        {
            removalNote = definition?.Note;
        }
        return rule;
    }

    internal IReadOnlyList<GoldfishCastingRestrictions.Rule> CastingRestrictions(string name, string frontOracle, bool permanent)
    {
        _cards.TryGetValue(name, out var definition);
        if (definition is { Enabled: false })
        {
            return [];
        }

        // Match the complete source line before the general parser strips quoted text.
        List<GoldfishCastingRestrictions.Rule>? matches = null;
        if (permanent)
        {
            foreach (string raw in frontOracle.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                if (_castingTemplates.TryGetValue(GoldfishCastingRestrictions.Normalize(raw), out var rule))
                {
                    (matches ??= []).Add(rule);
                }
            }
        }
        if (definition is { Local: true, CastingRestriction: { } declared }
            && matches?.Count(rule => rule == declared) != 1)
        {
            throw new InvalidDataException($"{definition.Path} castingRestriction.line — expected one printed restriction on a permanent.");
        }
        return matches is null ? [] : matches.AsReadOnly();
    }

    internal OracleClause? SharedClause(string action) => _sharedClauses.GetValueOrDefault(action);

    internal IReadOnlyList<GoldfishPrintedAbility> PrintedAbilities(string name) =>
        _cards.TryGetValue(name, out var definition) && definition.Card == name && definition.Enabled
            && definition.PrintedAbilities is { } abilities ? abilities : [];

    internal bool OwnsPrintedWording(string name, string line)
    {
        if (!_cards.TryGetValue(name, out var definition) || definition.Card != name)
        {
            return false;
        }
        var abilities = definition.Enabled ? definition.PrintedAbilities : Default._cards.GetValueOrDefault(name)?.PrintedAbilities;
        var saga = definition.Enabled ? definition.Saga : Default._cards.GetValueOrDefault(name)?.Saga;
        if (saga is { Land: false } && saga.Chapters.Any(chapter => chapter.Line == line))
        {
            return true;
        }
        return abilities?.Any(a => (a.WordingPrefix is { } prefix && line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            || (a.FollowingLines is not null && line.StartsWith("• ", StringComparison.Ordinal))) == true;
    }

    internal IReadOnlyList<GoldfishPrintedAbility> ProfileAbilities(string name, string[] lines)
    {
        var abilities = PrintedAbilities(name);
        if (abilities.Count == 0 && !_cards.ContainsKey(name))
        {
            List<GoldfishPrintedAbility>? shared = null;
            foreach (string line in lines)
            {
                if (_resourceTemplates.TryGetValue(line, out var replacement))
                {
                    (shared ??= []).Add(replacement);
                }
            }
            return shared is null ? [] : shared;
        }
        // Preserve sparse, single-line inputs previously handled by the generic parser.
        if (lines.Length == 1 && abilities.Count > 1 && !_cards[name].Local && abilities.All(a => a.WordingPrefix is not null))
        {
            return abilities.Where(a => a.Line == lines[0]).ToArray();
        }
        return abilities;
    }

    internal GoldfishLandFetch? LandFetch(GoldfishCard card)
    {
        if (!card.IsLand && !card.HasLandFace)
        {
            return null;
        }
        if (_cards.TryGetValue(card.Name, out var definition) && definition.Card == card.Name)
        {
            return definition.Enabled ? definition.LandFetch : null;
        }
        return FetchTemplate(card)?.LandFetch;
    }

    private Definition? FetchTemplate(GoldfishCard card) =>
        card.IsLand && card.OracleText.Length > 0 ? _fetchTemplates.GetValueOrDefault(card.OracleText.Trim()) : null;

    internal GoldfishLandTrigger? LandTrigger(string name) =>
        _cards.TryGetValue(name, out var definition) && definition.Card == name && definition.Enabled
            ? definition.LandTrigger : null;

    // A trailing proliferate instruction is already recognized by the generic parser.
    // Transfer only this one effect so the preceding selection resolves first.
    private static bool ReplacesProliferate(GoldfishCard card, GoldfishCardRule rule, string frontOracle)
    {
        if (!card.IsInstantOrSorcerySpell || card.WithoutNewRemoval is not null
            || card.Lines is not [{ Status: GoldfishLineStatus.PartlyRead }]
            || card.EffectLineIndexes is not [0] || card.Effects is not [var effect]
            || effect != new GoldfishCard.Effect(GoldfishCard.EffectKind.Proliferate, GoldfishCard.Trigger.Resolution, 1)
            || rule.When != GoldfishRuleEvent.SpellResolution
            || !rule.Line.StartsWith("Look at the top ", StringComparison.Ordinal)
            || !rule.Line.EndsWith(". Proliferate.", StringComparison.Ordinal)
            || rule.Actions is not [{ Action: GoldfishOperation.LookAtTop }, { Action: GoldfishOperation.Proliferate }])
        {
            return false;
        }

        string printed = GoldfishReadingReader.NormalizeLine(frontOracle);
        return printed == rule.Line || (printed.StartsWith(rule.Line + " (", StringComparison.Ordinal)
            && GoldfishCardProfiler.RuleLine(printed) == rule.Line);
    }

    // The named entry and the grant have separate ownership. A matching grant on a
    // different card never copies the named entry, including when a local override exists.
    private GoldfishCard BindArtifactMana(GoldfishCard card, Definition? definition, int frontCount, string frontOracle)
    {
        if (definition is { Enabled: false })
        {
            return card;
        }
        var declared = definition?.ArtifactMana;
        if (declared is null && !frontOracle.Contains("Tap an untapped artifact", StringComparison.Ordinal))
        {
            return card;
        }

        int tier = 0, index = -1;
        ArtifactManaGrant? grant = null;
        bool spacecraft = card.Types.HasFlag(GoldfishCard.CardType.Spacecraft);
        for (int i = 0; i < frontCount; i++)
        {
            var line = GoldfishOracle.ReadTier(card.Lines[i].Text, spacecraft, ref tier);
            var candidate = declared ?? _artifactManaTemplates.GetValueOrDefault(line);
            if (candidate is null || candidate.Line != line)
            {
                continue;
            }
            if (index >= 0 || !card.IsPermanent || card.EffectLineIndexes.Contains(i)
                || (card.Lines[i].Status != GoldfishLineStatus.Unread && !card.Lines[i].OnlyTierRead))
            {
                index = -1;
                break;
            }
            index = i;
            grant = candidate;
        }
        if (index < 0 || grant is null || !HasPrintedLine(grant.Line))
        {
            if (definition?.Local == true && declared is not null)
            {
                throw new InvalidDataException($"{definition.Path} artifactMana.line — {card.Name} requires one unclaimed printed artifact tap ability.");
            }
            return card;
        }

        var covered = card.Lines.ToArray();
        var baseline = card.WithoutNewRemoval?.FrontLines.ToArray();
        var effect = new GoldfishCard.Effect(GoldfishCard.EffectKind.ArtifactTapMana, GoldfishCard.Trigger.Continuous, 1)
        {
            ArtifactTapColor = grant.Color,
            MinimumCharge = covered[index].MinimumCharge,
        };
        covered[index] = covered[index] with { Status = GoldfishLineStatus.Read };
        if (baseline is not null)
        {
            baseline[index] = baseline[index] with { Status = GoldfishLineStatus.Read };
        }
        return card with
        {
            IsModelled = true,
            Effects = [.. card.Effects, effect],
            EffectLineIndexes = [.. card.EffectLineIndexes, index],
            Lines = Array.AsReadOnly(covered),
            WithoutNewRemoval = card.WithoutNewRemoval is { } old ? (old.Interaction, Array.AsReadOnly(baseline!)) : null,
        };

        bool HasPrintedLine(string text)
        {
            int charge = 0;
            int matches = 0;
            foreach (var line in frontOracle.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (GoldfishOracle.ReadTier(line, spacecraft, ref charge) == text)
                {
                    matches++;
                }
            }
            return matches == 1;
        }
    }

    internal GoldfishCounterDamage? CounterDamageTemplate =>
        _cards.Values.FirstOrDefault(definition => definition is { Enabled: true, CounterDamage: not null })?.CounterDamage;

    internal TableCounterspell.Rule? Counterspell(string name, GoldfishCard.CardType types, string text,
        out bool managed, out string? note)
    {
        managed = false;
        note = null;
        if (!_cards.TryGetValue(name, out var definition) || definition.Card != name)
        {
            return null;
        }
        if (!definition.Enabled)
        {
            managed = definition.Counterspell is not null || Default._cards.GetValueOrDefault(name)?.Counterspell is not null;
            return null;
        }
        if (definition.Counterspell is not { } rule)
        {
            return null;
        }
        managed = true;
        if (types != GoldfishCard.CardType.Instant || !rule.MatchesText(text, definition.Local))
        {
            if (definition.Local)
            {
                throw new InvalidDataException($"{definition.Path} counterspell — expected an instant with the printed instructions.");
            }
            return null;
        }
        note = definition.Note;
        return rule;
    }

    internal bool HasCounterTransformDefinition(string name) =>
        _cards.TryGetValue(name, out var d) && d.Card == name
        && (d.CounterTransform is not null || (!d.Enabled && Default._cards.GetValueOrDefault(name)?.CounterTransform is not null));

    internal GoldfishCard BindCounterTransform(ScryfallCardData raw, GoldfishCard card)
    {
        if (!_cards.TryGetValue(card.Name, out var d) || d.Card != card.Name || !d.Enabled || d.CounterTransform is not { } transform)
        {
            return card;
        }
        if (transform.Bind(raw, card) is { } bound)
        {
            return bound with { SimulationNote = d.Note };
        }
        if (d.Local)
        {
            throw new InvalidDataException($"{d.Path} counterTransform — expected matching mana, cast trigger and attack on a transforming creature.");
        }
        return card;
    }

    internal GoldfishCard Bind(GoldfishCard card, int frontCount, string frontOracle, string? printedCost = null, ScryfallCardData? printing = null)
    {
        _cards.TryGetValue(card.Name, out var definition);
        if (definition?.Card != card.Name)
        {
            definition = null;
        }
        if (definition?.Enabled != false)
        {
            card = StackAbilities.BindHexproof(card, frontOracle, frontCount);
        }
        card = BindArtifactMana(card, definition, frontCount, frontOracle);
        if (definition is not null && (definition.RestrictedMana
            ?? (!definition.Enabled ? Default._cards.GetValueOrDefault(card.Name)?.RestrictedMana : null)) is { } restricted)
        {
            card = BindRestrictedMana(card, definition, restricted, frontCount, frontOracle);
        }
        if (definition is null || definition.Counterspell is not null || definition.CoinTransform is not null)
        {
            return card;
        }
        if (definition.AttackTransform is not null)
        {
            return card;
        }
        if (definition.Enabled && definition.UntapLoop is { } loop)
        {
            if (!loop.Matches(card))
            {
                if (definition.Local)
                {
                    throw new InvalidDataException($"{definition.Path} untapLoop — expected matching abilities and source type.");
                }
                return card;
            }
            var covered = card.Lines.ToArray();
            bool skip = false;
            for (int i = 0; i < frontCount; i++)
            {
                string line = covered[i].Text;
                if (line == loop.SkipsUntap)
                {
                    skip = true;
                    covered[i] = covered[i] with { Status = GoldfishLineStatus.Read };
                }
                else if (loop.Abilities.Any(ability => line == ability.Line))
                {
                    // Only the complete verified loop is automated.
                    covered[i] = covered[i] with { Status = GoldfishLineStatus.PartlyRead };
                }
            }
            return card with
            {
                SkipsNormalUntap = skip,
                IsModelled = card.IsModelled || skip,
                Lines = Array.AsReadOnly(covered),
                SimulationNote = definition.Note,
            };
        }
        // A disabled or stale gift must not retain protection inferred from an individual phrase.
        if (definition.SpellResponse is { Gift: true } || (!definition.Enabled
            && Default._cards.GetValueOrDefault(card.Name)?.SpellResponse is { Gift: true }))
        {
            card = card with { Answers = GoldfishCard.Answer.None };
        }
        if (definition.Enabled && definition.SpellResponse is { } response)
        {
            if (!response.Matches(card, frontCount, frontOracle))
            {
                if (definition.Local)
                {
                    throw new InvalidDataException($"{definition.Path} spellResponse — expected the matching spell and complete instructions.");
                }
                return card;
            }

            var covered = card.Lines.ToArray();
            for (int i = 0; i < frontCount; i++)
            {
                // The discard policy always declines the optional recursive copy.
                covered[i] = covered[i] with
                {
                    Status = response.TargetsPlayer ? GoldfishLineStatus.PartlyRead : GoldfishLineStatus.Read,
                };
            }
            return card with
            {
                SpellResponse = response,
                Answers = response.Gift
                    ? GoldfishCard.Answer.TargetedRemoval | (response.Promise ? GoldfishCard.Answer.Destroy : GoldfishCard.Answer.None)
                    : GoldfishCard.Answer.None,
                TableInteraction = default,
                Effects = [],
                EffectLineIndexes = [],
                IsModelled = true,
                Lines = Array.AsReadOnly(covered),
                SimulationNote = definition.Note,
            };
        }
        if (definition.CounterTransform is not null)
        {
            return card;
        }
        if (definition.Enabled && definition.Storm is { } storm)
        {
            if (frontCount != 2 || !storm.Matches(card, frontOracle))
            {
                if (definition.Local)
                {
                    throw new InvalidDataException($"{definition.Path} storm — expected the matching keyword and spell effect.");
                }
                return card;
            }
            var covered = card.Lines.ToArray();
            for (int i = 0; i < frontCount; i++)
            {
                covered[i] = covered[i] with { Status = GoldfishLineStatus.Read };
            }
            // Preserve the ordinary proliferate action. The targeted life change needs a locked player.
            return card with
            {
                Storm = storm,
                TableInteraction = default,
                Effects = storm.ChooseNewTargets ? [] : card.Effects,
                EffectLineIndexes = storm.ChooseNewTargets ? [] : card.EffectLineIndexes,
                IsModelled = true,
                Lines = Array.AsReadOnly(covered),
                SimulationNote = definition.Note,
            };
        }
        if (definition.Enabled && definition.SubtypeSweep is { } group)
        {
            if (frontCount != 3 || !group.Matches(card, frontOracle))
            {
                if (definition.Local)
                {
                    throw new InvalidDataException($"{definition.Path} subtypeSweep — expected both printed destruction modes.");
                }
                return card;
            }
            var covered = card.Lines.ToArray();
            for (int i = 0; i < frontCount; i++)
            {
                covered[i] = covered[i] with { Status = GoldfishLineStatus.Read };
            }
            return card with
            {
                TableInteraction = new TableRemoval.Interaction(TableRemoval.Kind.Sweep, TableRemoval.Victims.Creature)
                {
                    SubtypeSweep = group,
                },
                Effects = [],
                EffectLineIndexes = [],
                IsSweeper = true,
                IsModelled = true,
                Lines = Array.AsReadOnly(covered),
                SimulationNote = definition.Note,
            };
        }
        if (definition.Enabled && definition.VariableSweep is { } sweep)
        {
            if (frontCount != 2 || !sweep.Matches(card, frontOracle))
            {
                if (definition.Local)
                {
                    throw new InvalidDataException($"{definition.Path} variableSweep — expected a matching spell, cost, and effect.");
                }
                return card;
            }
            var covered = card.Lines.ToArray();
            for (int i = 0; i < frontCount; i++)
            {
                covered[i] = covered[i] with { Status = GoldfishLineStatus.Read };
            }
            // These two complete instructions replace any approximation of the same text.
            return card with
            {
                VariableSweep = sweep,
                TableInteraction = default,
                Effects = [],
                EffectLineIndexes = [],
                IsSweeper = true,
                IsModelled = true,
                Lines = Array.AsReadOnly(covered),
                SimulationNote = definition.Note,
            };
        }
        if (definition.Enabled && definition.CounterDamage is { } outlet)
        {
            if (!outlet.Matches(card, printedCost, out bool canGrow))
            {
                if (definition.Local)
                {
                    throw new InvalidDataException($"{definition.Path} counterDamage — expected matching artifact creature abilities and mana cost.");
                }
                return card;
            }
            var covered = card.Lines.ToArray();
            for (int i = 0; i < frontCount; i++)
            {
                // The damage policy chooses opponents and only attempts a verified lethal sequence.
                covered[i] = covered[i] with
                {
                    Status = covered[i].Text == outlet.DamageLine ? GoldfishLineStatus.PartlyRead : GoldfishLineStatus.Read,
                };
            }
            return card with
            {
                CounterDamage = outlet with
                {
                    BoundText = card.OracleText,
                    CanGrow = canGrow,
                },
                IsModelled = true,
                Lines = Array.AsReadOnly(covered),
                SimulationNote = definition.Note,
            };
        }
        if (definition.Enabled && definition.Reanimation is { } reanimation)
        {
            if (card.Types != reanimation.Type || frontOracle.Trim().ReplaceLineEndings("\n") != reanimation.Text
                || card.Effects.Count != 0 || card.Search is not null)
            {
                if (definition.Local)
                {
                    throw new InvalidDataException($"{definition.Path} reanimation — expected the exact spell type and text for {card.Name}.");
                }
                return card;
            }
            var covered = card.Lines.ToArray();
            for (int index = 0; index < frontCount; index++)
            {
                // The legal policy currently chooses only cards in our own graveyard.
                covered[index] = covered[index] with { Status = index == 0 ? GoldfishLineStatus.PartlyRead : GoldfishLineStatus.Read };
            }
            return card with
            {
                Reanimation = reanimation,
                IsModelled = true,
                Lines = Array.AsReadOnly(covered),
                SimulationNote = definition.Note,
                IsTargetedRemoval = false,
                TableInteraction = default,
            };
        }
        if (!definition.Enabled && Default._cards.GetValueOrDefault(card.Name)?.SpellMode is { HasRemoval: true })
        {
            return card with { TableInteraction = default, IsTargetedRemoval = false };
        }
        if ((definition.Enabled ? definition : Default._cards.GetValueOrDefault(card.Name))?.SpellMode is { HasCastingChoice: true } casting)
        {
            return BindCastingChoice(card, definition, casting, frontOracle, printing);
        }
        if (definition.Enabled && definition.SpellMode is { } mode)
        {
            if (!card.IsInstantOrSorcerySpell || !card.Types.HasFlag(mode.Type)
                || frontOracle.Trim().ReplaceLineEndings("\n") != string.Join('\n', mode.Lines)
                || card.Effects.Count != 0 || card.Search is not null)
            {
                if (definition.Local)
                {
                    throw new InvalidDataException($"{definition.Path} spellMode — expected the exact unclaimed spell front for {card.Name}.");
                }
                // Keep the classifier's unsupported marker for saved readings, without granting removal.
                return mode.HasRemoval && (card.IsTargetedRemoval || card.TableInteraction.IsSupported)
                    ? card with { TableInteraction = default, IsTargetedRemoval = false } : card;
            }

            // A modal selection is partial coverage. Saved readings can still replace it.
            var covered = card.Lines.ToArray();
            for (int index = 0; index < frontCount; index++)
            {
                if (mode.Choice == 0 || (mode.Choice > 0 && covered[index].Text == mode.Lines[mode.Choice])
                    || mode.Removal.Any(option => covered[index].Text == mode.Lines[option.Choice]))
                {
                    covered[index] = covered[index] with
                    {
                        Status = mode.Choice == 0 ? GoldfishLineStatus.Read : GoldfishLineStatus.PartlyRead,
                    };
                }
            }
            return card with
            {
                SpellMode = mode,
                IsModelled = true,
                Lines = Array.AsReadOnly(covered),
                SimulationNote = definition.Note,
                IsSweeper = false,
                IsTargetedRemoval = mode.HasRemoval,
                TableInteraction = mode.HasRemoval
                    ? new(TableRemoval.Kind.Targeted) { ModalSource = card with { SpellMode = mode } }
                    : default,
            };
        }
        if (definition.Ritual is not null || (!definition.Enabled && Default._cards.GetValueOrDefault(card.Name)?.Ritual is not null))
        {
            return ReadPrintedMana(BindRitual(card, definition), definition, frontCount, frontOracle);
        }
        if (HasConditionalManaDefinition(card.Name))
        {
            var ability = definition.ConditionalMana ?? Default._cards[card.Name].ConditionalMana!;
            return BindConditionalMana(card, definition, ability, frontCount, frontOracle);
        }
        if (!definition.Enabled)
        {
            if (Default._cards.GetValueOrDefault(card.Name)?.Rules is [var shipped]
                && ReplacesProliferate(card, shipped, frontOracle))
            {
                return card with
                {
                    Effects = [],
                    EffectLineIndexes = [],
                    Lines = [card.Lines[0] with { Status = GoldfishLineStatus.Unread }],
                    IsModelled = card.HasModelledRole || card.SimulationNote is not null,
                };
            }
            // ProducedMana includes the damaging colors. Disabling that mode must never make them free.
            if (!Default._cards.TryGetValue(card.Name, out var bundled) || bundled.DamageManaColors == ManaColor.None)
            {
                return card;
            }
            var safe = (card.PermanentMana.Colors & ManaColor.Colorless) != 0
                ? new GoldfishCard.Mana(ManaColor.Colorless, 1) : default;
            return card with { PermanentMana = safe };
        }
        if (definition.ChargeMana || definition.DamageManaColors != ManaColor.None)
        {
            if (card.IsLand || !card.IsPermanent || !card.Types.HasFlag(GoldfishCard.CardType.Artifact)
                || (definition.ChargeMana && card.IsCreature)
                || card.ConditionalMana != GoldfishCard.ManaCondition.None || card.SacrificeMana.Amount != 0)
            {
                if (definition.Local)
                {
                    string field = definition.ChargeMana ? "chargeMana" : "manaModes";
                    throw new InvalidDataException($"{definition.Path} {field} — {card.Name} requires a compatible artifact without conflicting mana abilities.");
                }
                return card;
            }
            return ReadPrintedMana(BindManaModes(card, definition), definition, frontCount, frontOracle);
        }

        if (definition.Clause is not null)
        {
            if (definition.Local && (card.ClauseLine is not int bound
                || GoldfishRuleOwnership.OwnsNativeLine(card, GoldfishReadingReader.NormalizeLine(card.Lines[bound].Text))))
            {
                throw new InvalidDataException($"{definition.Path} clause — {card.Name} requires a unique unclaimed instruction with matching timing.");
            }
            if (definition.PrintedAbilities is null)
            {
                return card;
            }
        }

        if (definition.PrintedAbilities is { } declared)
        {
            if (definition.Local && (!card.PrintedAbilitiesBound
                || declared.Any(ability => GoldfishRuleOwnership.OwnsNativeLine(card, ability.Line))))
            {
                throw new InvalidDataException($"{definition.Path} abilities — {card.Name} requires unique, unclaimed front lines with matching source types.");
            }
            if (card.PrintedAbilitiesBound && declared.Any(IsPartialGrant))
            {
                // Partial grants and counter transfers cover only the modeled events and counter kinds.
                var coverage = card.Lines.ToArray();
                for (int i = 0; i < frontCount; i++)
                {
                    if (declared.Any(ability => IsPartialGrant(ability) && ability.Line == coverage[i].Text))
                    {
                        coverage[i] = coverage[i] with { Status = GoldfishLineStatus.PartlyRead };
                    }
                }
                return card with { Lines = Array.AsReadOnly(coverage) };
            }
            return card;

            static bool IsPartialGrant(GoldfishPrintedAbility ability) =>
                ability.Effect.Kind is GoldfishCard.EffectKind.StoreCounters or GoldfishCard.EffectKind.MoveCounters
                    or GoldfishCard.EffectKind.GrantFlash or GoldfishCard.EffectKind.GrantFlashLegendaryOrArtifact
                    or GoldfishCard.EffectKind.AdditionalLegendaryOrArtifactEntry or GoldfishCard.EffectKind.AdditionalTrigger
                    or GoldfishCard.EffectKind.AddExistingCounter;
        }

        if (definition.Saga is not null)
        {
            return GoldfishCardProfiler.BindSaga(card, definition, frontOracle, frontCount);
        }
        if (definition.LandUpkeep is { } upkeep)
        {
            int index = FindLandLine(upkeep.Line, null);
            if (index < 0)
            {
                if (definition.Local)
                {
                    throw new InvalidDataException($"{definition.Path} landUpkeep.line — {card.Name} requires one unclaimed land ability.");
                }
            }
            else
            {
                card = CoverLandLine(index) with
                {
                    Effects = [.. card.Effects, upkeep.Effect],
                    EffectLineIndexes = [.. card.EffectLineIndexes, index],
                };
            }
        }

        if (definition.LandChannel is { } channel)
        {
            string? prior = definition.Local ? null
                : channel.Line.Replace("Discard this card:", $"Discard {card.Name}:", StringComparison.Ordinal);
            int index = FindLandLine(channel.Line, prior);
            if (index < 0)
            {
                if (definition.Local)
                {
                    throw new InvalidDataException($"{definition.Path} landChannel.line — {card.Name} requires one unclaimed channel ability.");
                }
                return card;
            }
            return CoverLandLine(index) with { LandChannel = channel };
        }

        if (definition.LandActivation is { } activation)
        {
            string? prior = !definition.Local && activation.Sacrifice
                ? activation.Line.Replace(", Sacrifice this land:", $", Sacrifice {card.Name}:", StringComparison.Ordinal)
                : null;
            int index = FindLandLine(activation.Line, prior);
            if (index < 0)
            {
                if (definition.Local)
                {
                    throw new InvalidDataException($"{definition.Path} landActivation.line — {card.Name} requires one unclaimed land ability.");
                }
                return card;
            }
            return CoverLandLine(index) with { LandActivation = activation };
        }

        int FindLandLine(string line, string? prior)
        {
            int index = -1;
            for (int i = 0; i < frontCount; i++)
            {
                if (card.Lines[i].Text != line && card.Lines[i].Text != prior)
                {
                    continue;
                }
                if (index >= 0 || card.Lines[i].Status != GoldfishLineStatus.Unread || card.EffectLineIndexes.Contains(i))
                {
                    return -1;
                }
                index = i;
            }
            return card.IsLand ? index : -1;
        }

        GoldfishCard CoverLandLine(int index)
        {
            var covered = card.Lines.ToArray();
            covered[index] = covered[index] with { Status = GoldfishLineStatus.Read };
            return card with
            {
                IsModelled = true,
                SimulationNote = definition.Note,
                Lines = Array.AsReadOnly(covered),
            };
        }

        if (definition.LandUpkeep is not null)
        {
            return card;
        }
        if (definition.LandEntry is not null || definition.LandTrigger is not null || definition.LandFetch is not null)
        {
            if (!card.IsLand && card.HasLandFace && definition.LandEntry is { Condition: GoldfishLandCondition.PayLife } entry)
            {
                string printed = $"As this land enters, you may pay {entry.Count} life. If you don't, it enters tapped.";
                var covered = card.Lines.ToArray();
                int index = Array.FindIndex(covered, frontCount, line => line.Text == printed);
                if (index < 0 || printing?.CardFaces is not [_, { TypeLine: "Land", OracleText: { } raw }]
                    || raw.Split('\n', StringSplitOptions.TrimEntries).Count(line => line == printed) != 1)
                {
                    if (definition.Local)
                    {
                        throw new InvalidDataException($"{definition.Path} landEntry — {card.Name} requires the exact life payment on its land back.");
                    }
                    return card;
                }
                covered[index] = covered[index] with { Status = GoldfishLineStatus.Read };
                card = card with { Lines = Array.AsReadOnly(covered), LandBackLifeCost = entry.Count };
            }
            if (!card.HasLandFace && !card.IsLand)
            {
                if (definition.Local)
                {
                    string field = definition.LandEntry is not null ? "landEntry" : definition.LandFetch is not null ? "landFetch" : "landTrigger";
                    throw new InvalidDataException($"{definition.Path} {field} — {card.Name} has no land face.");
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
        if (definition.Loyalty is { } modes)
        {
            var choices = new List<GoldfishLoyaltyMode>();
            string[] raw = frontOracle.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            foreach (var candidate in modes)
            {
                int[] matching = Enumerable.Range(0, raw.Length)
                    .Where(i => candidate.MatchesLine(raw[i])).ToArray();
                if (card.IsPlaneswalker && !card.IsLand
                    && matching is [int index] && index < frontCount
                    && GoldfishCardProfiler.RuleLine(raw[index]) == GoldfishCardProfiler.RuleLine(lines[index].Text)
                    && lines[index].Status == GoldfishLineStatus.Unread && !card.EffectLineIndexes.Contains(index))
                {
                    choices.Add(candidate with { LineIndex = index });
                    lines[index] = lines[index] with { Status = GoldfishLineStatus.Read };
                    if (baseline is not null)
                    {
                        baseline[index] = lines[index];
                    }
                }
                else if (definition.Local)
                {
                    throw new InvalidDataException($"{definition.Path} loyalty — expected an unclaimed printed planeswalker ability: {candidate.Line}");
                }
            }
            if (choices.Count > 0)
            {
                card = card with { LoyaltyModes = choices.AsReadOnly() };
                emittedEffect = true;
            }
        }
        if (definition.Activation is { } activated)
        {
            int[] matches = Enumerable.Range(0, frontCount)
                .Where(i => GoldfishReadingReader.NormalizeLine(lines[i].Text) == activated.Line).ToArray();
            // The profiler strips quoted abilities from lines. Check the intact instruction too.
            bool complete = frontOracle.Split('\n', StringSplitOptions.TrimEntries).Count(raw => raw == activated.Line) == 1;
            if (complete && matches is [int index] && card.IsPermanent && !card.IsLand
                && (card.Types & activated.RequiredTypes) == activated.RequiredTypes
                && lines[index].Status == GoldfishLineStatus.Unread
                && (baseline is null || baseline[index].Status == GoldfishLineStatus.Unread)
                && !card.EffectLineIndexes.Contains(index)
                && !GoldfishRuleOwnership.OwnsNativeLine(card, activated.Line))
            {
                card = card with
                {
                    Effects = [.. card.Effects, activated.Effect with { MinimumCharge = lines[index].MinimumCharge }],
                    EffectLineIndexes = [.. card.EffectLineIndexes, index],
                };
                lines[index] = lines[index] with { Status = GoldfishLineStatus.Read };
                if (baseline is not null)
                {
                    baseline[index] = baseline[index] with { Status = GoldfishLineStatus.Read };
                }
                emittedEffect = true;
            }
            else if (definition.Local)
            {
                throw new InvalidDataException($"{definition.Path} {ActivationKey(activated)}.line — expected one unclaimed printed ability on a nonland permanent.");
            }
        }

        for (int i = 0; i < definition.Rules.Length; i++)
        {
            var rule = definition.Rules[i];
            if (rule.Actions[0].Action == GoldfishOperation.Mill && (card.IsLand || !card.IsPermanent
                || !card.Types.HasFlag(GoldfishCard.CardType.Artifact)))
            {
                if (!definition.Local)
                {
                    continue;
                }
                throw Invalid("expected a nonland artifact");
            }
            if (rule.AttackEntry && !card.IsCreature && !card.Types.HasFlag(GoldfishCard.CardType.Spacecraft))
            {
                if (!definition.Local)
                {
                    continue;
                }
                throw Invalid("expected a creature or Spacecraft");
            }
            // The ordinary parser strips granted text inside quotation marks. Keep its coverage
            // checks, but require the complete printed line for tokens and opponent payments.
            if (rule.Actions[0].Action == GoldfishOperation.ProtectPermanents
                && (!card.Types.HasFlag(GoldfishCard.CardType.Instant) || frontOracle.Trim() != rule.Line))
            {
                if (!definition.Local)
                {
                    continue;
                }
                throw Invalid("permanent protection requires the exact printed instant");
            }
            int flashbackIndex = -1;
            bool copy = rule.Actions is [{ Action: GoldfishOperation.CopyNextSpell }];
            // Older readings may contain only the first instruction. They grant no graveyard permission.
            if (copy && !definition.Local && frontCount == 1 && frontOracle.Trim() == rule.Line)
            {
                rule = rule with { Flashback = null };
            }
            if (rule.Flashback is { } flashback)
            {
                string keywordLine = $"Flashback {flashback}";
                var rawLines = frontOracle.Split('\n', StringSplitOptions.TrimEntries);
                bool hasKeyword = copy
                    ? rawLines.Length == 2 && rawLines[0] == rule.Line && (rawLines[1] == keywordLine
                        || rawLines[1] == keywordLine + " (You may cast this card from your graveyard for its flashback cost. Then exile it.)")
                    : rawLines.Any(raw => raw == keywordLine || (raw.StartsWith(keywordLine + " (", StringComparison.Ordinal) && raw.EndsWith(')')));
                int[] printedCosts = Enumerable.Range(0, frontCount)
                    .Where(i => GoldfishCardProfiler.RuleLine(lines[i].Text) == keywordLine).ToArray();
                if (!hasKeyword || printedCosts.Length != 1 || lines[printedCosts[0]].Status != GoldfishLineStatus.Unread
                    || (baseline is not null && baseline[printedCosts[0]].Status != GoldfishLineStatus.Unread)
                    || !card.IsInstantOrSorcerySpell || card.IsLand || card.CastingCost.HasX || definition.Rules.Length != 1)
                {
                    if (!definition.Local)
                    {
                        continue;
                    }
                    throw Invalid("expected one matching unclaimed flashback cost on an instant or sorcery");
                }
                flashbackIndex = printedCosts[0];
            }
            bool token = rule.Actions[0].Token is not null;
            string key = token ? GoldfishCardProfiler.RuleLine(rule.Line) : rule.Line;
            bool payment = rule.When == GoldfishRuleEvent.OpponentCastsSpell
                && rule.Actions[0].Action is GoldfishOperation.DrawUnlessPaid or GoldfishOperation.DrainCaster;
            bool printed = !token && !payment
                || frontOracle.Split('\n').Any(raw => GoldfishReadingReader.NormalizeLine(raw) == rule.Line);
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
            if (GoldfishLoyaltyMode.IsCostLine(rule.Line))
            {
                throw Invalid("use a loyalty ability for a signed loyalty cost");
            }
            if (rule.When == GoldfishRuleEvent.SpellResolution)
            {
                if (!card.IsInstantOrSorcerySpell)
                {
                    throw Invalid("spellResolution requires an instant or sorcery front face");
                }
            }
            else if (card.IsLand || !card.IsPermanent)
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
            if (_scalingTemplates.Kind(card.Name, rule.Line) is { } expected && rule.Actions[0].Token != expected)
            {
                throw Invalid("action does not match the printed scaling token");
            }
            if (GoldfishRuleOwnership.OwnsNativeLine(card, rule.Line))
            {
                throw Invalid("existing native ability owns this line");
            }
            if (ReplacesProliferate(card, rule, frontOracle))
            {
                card = card with { Effects = [], EffectLineIndexes = [] };
                line = line with { Status = GoldfishLineStatus.Unread };
            }
            // The solo answer flags recognize this exact instant but never grant abilities at the table.
            bool abstractProtection = rule.Actions[0].Action == GoldfishOperation.ProtectPermanents
                && card.Answers == (GoldfishCard.Answer.TargetedRemoval | GoldfishCard.Answer.Destroy)
                && card.Effects.Count == 0 && card.TableInteraction.Kind == TableRemoval.Kind.None;
            // A recognized Station tier is metadata, not an owner of the trigger body.
            bool Unclaimed(GoldfishOracleLine candidate) => candidate.Status == GoldfishLineStatus.Unread
                || (abstractProtection && candidate.Status == GoldfishLineStatus.Read)
                || ((rule.When == GoldfishRuleEvent.CastSpell || rule.AttackEntry) && candidate.OnlyTierRead);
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

            if (flashbackIndex >= 0)
            {
                card = card with { FlashbackCost = GoldfishCostParser.Parse(rule.Flashback!) };
                lines[flashbackIndex] = lines[flashbackIndex] with { Status = GoldfishLineStatus.Read };
                if (baseline is not null)
                {
                    baseline[flashbackIndex] = baseline[flashbackIndex] with { Status = GoldfishLineStatus.Read };
                }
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
        foreach (var land in cards.Values.Where(c => c.IsLand).OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            if (!_cards.ContainsKey(land.Name) && FetchTemplate(land) is { } template)
            {
                result.Add($"{land.Name} (bundled {template.Path}) landFetch {template.Note}");
            }
        }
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

            if (d.Loyalty is { } loyalty)
            {
                foreach (var mode in loyalty)
                {
                    string status = card.LoyaltyModes.Any(m => m.Line == mode.Line) ? "bound" : "unmatched";
                    result.Add($"{owner} loyalty {status} {mode.Line}");
                }
            }
            if (d.TargetedSpell is { } target)
            {
                string status = card.TypedTarget == target ? "bound" : "unmatched";
                result.Add($"{owner} targetedSpell {status} {target.Action} {target.Target}");
            }
            if (d.CastingRestriction is { } restriction)
            {
                string status = !card.CastingRestrictions.Contains(restriction) ? "unmatched"
                    : restriction.ActivationTypes != GoldfishCard.CardType.None ? "casts only" : "bound";
                result.Add($"{owner} castingRestriction {status} {restriction.Line}");
            }
            if (d.Clause is { } clause)
            {
                string status = card.ClauseLine.HasValue ? "bound" : "unmatched";
                result.Add($"{owner} {status} {clause.Effect.Kind} {clause.Text}");
            }
            if (d.PrintedAbilities is { } printed)
            {
                foreach (var ability in printed)
                {
                    string status = card.PrintedAbilitiesBound ? "bound" : "unmatched";
                    result.Add($"{owner} {status} {ability.Effect.Kind} {ability.Line}");
                }
            }
            if (d.Counterspell is { } counter)
            {
                string status = TableCounterspell.Response(card) == counter ? "bound" : "unmatched";
                result.Add($"{owner} {status} counterspell {d.Note}");
            }
            if (d.CoinTransform is not null)
            {
                string status = card.ReturnedPlaneswalker is not null ? "bound" : "unmatched";
                result.Add($"{owner} {status} coinTransform {d.Note}");
            }
            if (d.AttackTransform is not null)
            {
                string status = card.AttackTransform is not null ? "bound" : "unmatched";
                result.Add($"{owner} {status} attackTransform {d.Note}");
            }
            if (d.UntapLoop is not null)
            {
                string status = UntapLoop(card) is not null ? "bound" : "unmatched";
                result.Add($"{owner} {status} untapLoop {d.Note}");
            }
            if (d.SpellResponse is { } response)
            {
                string status = card.SpellResponse == response ? "bound" : "unmatched";
                result.Add($"{owner} {status} spellResponse {response.Effect} {d.Note}");
            }
            if (d.CounterTransform is not null)
            {
                string status = card.CounterTransformFace is not null ? "bound" : "unmatched";
                result.Add($"{owner} {status} counterTransform {d.Note}");
            }
            if (d.Storm is { } storm)
            {
                string status = card.Storm == storm ? "bound" : "unmatched";
                result.Add($"{owner} {status} storm {storm.EffectLine}");
            }
            if (d.SubtypeSweep is { } group)
            {
                string status = card.TableInteraction.SubtypeSweep == group ? "bound" : "unmatched";
                result.Add($"{owner} {status} subtypeSweep destroy {group.Subtype}");
            }
            if (d.VariableSweep is { } sweep)
            {
                string status = card.VariableSweep == sweep ? "bound" : "unmatched";
                result.Add($"{owner} {status} variableSweep {sweep.Cost} {sweep.Effect} maxX={sweep.MaxX}");
            }
            if (d.CounterDamage is { } outlet)
            {
                string status = card.CounterDamage is not null ? "bound" : "unmatched";
                result.Add($"{owner} {status} counterDamage X symbols={outlet.ManaPerX}");
            }
            if (d.Reanimation is { } reanimation)
            {
                string status = card.Reanimation == reanimation ? "bound" : "unmatched";
                result.Add($"{owner} {status} reanimation {d.Note}");
            }
            if (d.SpellMode is { } spellMode)
            {
                string status = card.SpellMode == spellMode ? "bound" : "unmatched";
                result.Add($"{owner} {status} spellMode {spellMode.Action} {d.Note}");
            }
            if (d.Ritual is not null)
            {
                result.Add($"{owner} ritual {d.Note}");
            }
            if (d.RestrictedMana is { } tap)
            {
                string status = card.RestrictedSpellMana == tap.Output ? "bound" : "unmatched";
                result.Add($"{owner} restrictedMana {status} {tap.Boosted}");
            }
            if (d.ConditionalMana is { } manaMode)
            {
                string status = card.ConditionalMana == manaMode.Condition ? "bound" : "unmatched";
                result.Add($"{owner} conditionalMana {status} {GoldfishCardRuleReader.RuleName(manaMode.Condition)} {manaMode.Line}");
            }
            if (d.ArtifactMana is { } grant)
            {
                string status = card.Effects.Any(effect => effect.Kind == GoldfishCard.EffectKind.ArtifactTapMana)
                    ? "bound" : "unmatched";
                result.Add($"{owner} artifactMana {status} {grant.Line}");
            }
            if (d.ChargeMana)
            {
                result.Add($"{owner} chargeMana sunburst, remove a charge counter for one mana of any color");
            }
            if (d.DamageManaColors != ManaColor.None)
            {
                result.Add($"{owner} manaModes colorless or {d.DamageManaColors} for 1 damage");
            }
            if (d.LandEntry is { } entry)
            {
                string status = LandEntry(card) is null ? "unmatched " : "";
                result.Add($"{owner} landEntry {status}{GoldfishCardRuleReader.RuleName(entry.Condition)}");
            }

            if (d.Saga is { } saga)
            {
                foreach (var chapter in saga.Chapters)
                {
                    string status = card.Saga is null ? "unmatched" : "bound";
                    result.Add($"{owner} saga chapter {chapter.Number} {status} {chapter.Line}");
                }
            }

            if (d.Activation is { } activated)
            {
                string status = card.Effects.Contains(activated.Effect) ? "bound" : "unmatched";
                result.Add($"{owner} {ActivationKey(activated)} {status} {activated.Line}");
            }

            if (d.LandUpkeep is { } upkeep)
            {
                string status = card.Effects.Contains(upkeep.Effect) ? "bound" : "unmatched";
                result.Add($"{owner} landUpkeep {status} {upkeep.Line}");
            }

            if (d.LandChannel is { } channel)
            {
                string status = card.LandChannel is null ? "unmatched" : "bound";
                result.Add($"{owner} landChannel {status} {channel.Line}");
            }

            if (d.LandActivation is { } landAction)
            {
                string status = card.LandActivation is null ? "unmatched" : "bound";
                result.Add($"{owner} landActivation {status} {landAction.Line}");
            }

            if (d.LandFetch is { } fetch)
            {
                result.Add($"{owner} landFetch basicOnly={fetch.BasicOnly} types={fetch.Types} payLife={fetch.PayLife}"
                    + $" entersTapped={fetch.EntersTapped} untapAtLands={fetch.UntapAtLands}");
            }
            if (d.LandTrigger is { } trigger)
            {
                string when = trigger.UntappedOnly ? "entersUntapped" : "enters";
                var action = trigger.Default.Actions[0];
                result.Add($"{owner} landTrigger {when} {GoldfishCardRuleReader.RuleName(action.Action)} {action.Count}");
                if (trigger.OnDescendShortfall is { } alternative)
                {
                    var mode = alternative.Actions[0];
                    result.Add($"{owner} onDescendShortfall {GoldfishCardRuleReader.RuleName(mode.Action)} {mode.Count} above {trigger.LifeFloor} life");
                }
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
                    or GoldfishRuleEvent.OpponentSearchesLibrary or GoldfishRuleEvent.OpponentDrawsSecondCard
                    or GoldfishRuleEvent.OpponentDrawStep or GoldfishRuleEvent.CreatureDealsCombatDamageToYou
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
