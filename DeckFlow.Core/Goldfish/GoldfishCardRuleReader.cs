using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Reads one bounded document and accumulates independent field errors before compiling any rules.</summary>
internal sealed partial class GoldfishCardRuleReader(string path, List<string> errors)
{
    internal sealed record Definition(string Path, string Card, string Note, bool Enabled,
        GoldfishCardRule[] Rules, string Digest, bool Local, GoldfishLandEntry? LandEntry = null, GoldfishLandTrigger? LandTrigger = null,
        ManaColor DamageManaColors = ManaColor.None, bool ChargeMana = false, GoldfishRitual? Ritual = null,
        string? ManaOracle = null,
        GoldfishPrintedAbility[]? PrintedAbilities = null, GoldfishLandFetch? LandFetch = null, string? LandText = null,
        OracleClause? Clause = null,
        RestrictedTap? RestrictedMana = null, ArtifactManaGrant? ArtifactMana = null,
        GoldfishPrintedAbility? Activation = null,
        GoldfishLandChannel? LandChannel = null,
        GoldfishCounterTransform? CounterTransform = null,
        GoldfishSpellResponse? SpellResponse = null,
        GoldfishLandActivation? LandActivation = null, GoldfishPrintedAbility? LandUpkeep = null, GoldfishSaga? Saga = null,
        ConditionalManaAbility? ConditionalMana = null, GoldfishComboPolicy? ComboPolicy = null,
        GoldfishCastingRestrictions.Rule? CastingRestriction = null, GoldfishTargetProfile? TargetedSpell = null,
        GoldfishCardStorm? Storm = null,
        GoldfishCardVariableSweep? VariableSweep = null,
        GoldfishSubtypeSweep? SubtypeSweep = null,
        GoldfishCounterDamage? CounterDamage = null,
        GoldfishCardSpellMode? SpellMode = null, TableCounterspell.Rule? Counterspell = null,
        GoldfishLoyaltyMode[]? Loyalty = null, GoldfishUntapLoop? UntapLoop = null,
        GoldfishReanimation? Reanimation = null, GoldfishCardStackAbilities? StackAbilities = null,
        GoldfishCoinTransform? CoinTransform = null, GoldfishAttackTransform? AttackTransform = null);

    internal Definition? Read(Stream stream, bool local)
    {
        const int Limit = 64 * 1024;
        byte[] bytes = new byte[Limit + 1];
        int length = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (length > Limit)
        {
            errors.Add($"{path} — file exceeds {Limit} bytes.");
            return null;
        }

        try
        {
            int start = bytes.AsSpan(0, length).StartsWith(Encoding.UTF8.Preamble) ? 3 : 0;
            using var document = JsonDocument.Parse(bytes.AsMemory(start, length - start), new() { MaxDepth = 16 });
            JsonElement root = document.RootElement;
            if (!local && root.ValueKind == JsonValueKind.Array)
            {
                return ReadShipped(root);
            }

            // Only bundled templates may apply across names. A local override always selects one card.
            if (!local && Has(root, "stackAbilities"))
            {
                const string At = "stackAbilities";
                Fields(root, "", At, "note");
                var abilities = Get(root, At);
                Fields(abilities, At, "any", "noncreature", "firstNoncreatureEachTurn", "drawUnlessPaid", "mayDrawUnlessPaid",
                    "sourcePower", "drainCaster", "whileControlled", "untilEndOfTurn", "firstStrike", "doubleStrike", "infect",
                    "flash", "station", "flying", "instantSorceryDiscount");
                string Wording(string key)
                {
                    string text = Text(abilities, key, At);
                    if (text.Any(char.IsControl))
                    {
                        Error($"{At}.{key}", "expected one printed instruction");
                    }
                    return text;
                }
                var templates = new GoldfishCardStackAbilities(Wording("any"), Wording("noncreature"),
                    Wording("firstNoncreatureEachTurn"), Wording("drawUnlessPaid"), Wording("mayDrawUnlessPaid"),
                    Wording("sourcePower"), Wording("drainCaster"), Wording("whileControlled"), Wording("untilEndOfTurn"),
                    Wording("firstStrike"), Wording("doubleStrike"), Wording("infect"), Wording("flash"),
                    Wording("station"), Wording("flying"), Wording("instantSorceryDiscount"));
                if (!templates.TryDiscount(templates.InstantSorceryDiscount.Replace("{amount}", "{1}", StringComparison.Ordinal), out _))
                {
                    Error($"{At}.instantSorceryDiscount", "expected a single {amount} placeholder");
                }
                if (templates.StaticWard == templates.TemporaryWard || !templates.RequiredDraw.Contains("{cost}", StringComparison.Ordinal)
                    || !templates.OptionalDraw.Contains("{cost}", StringComparison.Ordinal) || !templates.Drain.Contains("{count}", StringComparison.Ordinal))
                {
                    Error(At, "expected distinct player grants and parameterized payment instructions");
                }
                return new(path, "", Text(root, "note", ""), true, [], Digest(root), false, StackAbilities: templates);
            }
            if (!local && Has(root, "resolveIndividually"))
            {
                Fields(root, "", "resolveIndividually", "boundedLoops", "investigation", "settledLandAbilities", "note");
                var settled = !Has(root, "settledLandAbilities") ? [] : Items(root, "settledLandAbilities", "", SettledLandAbility);
                if (settled.Select(entry => entry.Line).Distinct(StringComparer.Ordinal).Count() != settled.Length)
                {
                    Error("settledLandAbilities", "expected distinct land instructions");
                }
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string[] Pieces(JsonElement item, string at)
                {
                    var names = Items(item, "pieces", at, (name, field) => Choice(name, field, []));
                    if (names.Length is < 2 or > 4 || names.Any(name => name != name.Trim() || name.Any(char.IsControl))
                        || names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
                    {
                        Error(at + ".pieces", "expected two to four distinct card names without outer whitespace or controls");
                    }
                    var sorted = names.Order(StringComparer.OrdinalIgnoreCase);
                    if (!seen.Add(string.Join('\n', sorted)))
                    {
                        Error(at + ".pieces", "duplicate combination regardless of piece order");
                    }
                    return names;
                }

                var combos = Items(root, "resolveIndividually", "", (item, at) =>
                {
                    Fields(item, at, "pieces");
                    return Pieces(item, at);
                });
                var loops = !Has(root, "boundedLoops") ? [] : Items(root, "boundedLoops", "", (item, at) =>
                {
                    var names = Pieces(item, at);
                    var action = TypedChoice<EffectKind>(item, "activate", at,
                        [EffectKind.DoubleCreatureCounters, EffectKind.SacrificeArtifactForCounter, EffectKind.SacrificeFoodForDraw]);
                    bool doubling = action == EffectKind.DoubleCreatureCounters;
                    bool food = action == EffectKind.SacrificeFoodForDraw;
                    Fields(item, at, doubling ? ["activate", "pieces", "fuel"]
                        : food ? ["activate", "pieces", "foodCost"] : ["activate", "pieces"]);
                    int foodCost = food ? Count(item, "foodCost", at, 100) : 0;
                    bool treasure = doubling && Text(item, "fuel", at, "treasure", "tokenMana") == "treasure";
                    if (doubling && names.Length != 3 || food && names.Length != 2
                        || action == EffectKind.SacrificeArtifactForCounter && names.Length is not (2 or 3))
                    {
                        Error(at + ".pieces", "unexpected piece count for the selected replay");
                    }
                    return new GoldfishComboPolicy.Loop(names, action, treasure, foodCost);
                });
                GoldfishComboPolicy.InvestigationPlan? plan = null;
                if (Has(root, "investigation"))
                {
                    const string At = "investigation";
                    var choices = Get(root, At);
                    Fields(choices, At, "counterGoal", "extraTriggerGoal", "reserveTriggers");
                    int goal = Count(choices, "counterGoal", At, GoldfishTriggerQueue.Limit);
                    int extra = Count(choices, "extraTriggerGoal", At, goal);
                    int reserve = Count(choices, "reserveTriggers", At, GoldfishTriggerQueue.Limit - 1);
                    plan = new(goal, extra, reserve);
                }
                return new(path, "", Text(root, "note", ""), true, [], Digest(root), false, ComboPolicy: new(combos, loops, settled) { Investigation = plan });
            }
            if (!local && Has(root, "landText"))
            {
                Fields(root, "", "landText", "note", "landFetch");
                return new(path, "", Text(root, "note", ""), true, [], Digest(root), false,
                    LandFetch: LandFetch(Get(root, "landFetch")), LandText: Text(root, "landText", ""));
            }

            if (Has(root, "coinTransform"))
            {
                Fields(root, "", "card", "note", "coinTransform");
                string transformName = Text(root, "card", "");
                return new(path, transformName, Text(root, "note", ""), true, [], Digest(root), local,
                    CoinTransform: ReadCoinTransform(Get(root, "coinTransform"), transformName));
            }
            if (Has(root, "attackTransform"))
            {
                Fields(root, "", "card", "note", "attackTransform");
                string transformCard = Text(root, "card", "");
                return new(path, transformCard, Text(root, "note", ""), true, [], Digest(root), local,
                    AttackTransform: ReadAttackTransform(Get(root, "attackTransform"), transformCard));
            }
            if (Has(root, "untapLoop"))
            {
                Fields(root, "", "card", "note", "untapLoop");
                return new(path, Text(root, "card", ""), Text(root, "note", ""), true, [], Digest(root), local,
                    UntapLoop: ReadUntapLoop(Get(root, "untapLoop")));
            }
            if (Has(root, "spellResponse"))
            {
                Fields(root, "", "card", "note", "spellResponse");
                return new(path, Text(root, "card", ""), Text(root, "note", ""), true, [], Digest(root), local,
                    SpellResponse: ReadSpellResponse(Get(root, "spellResponse")));
            }
            if (Has(root, "counterTransform"))
            {
                Fields(root, "", "card", "note", "counterTransform");
                string name = Text(root, "card", "");
                return new(path, name, Text(root, "note", ""), true, [], Digest(root), local,
                    CounterTransform: ReadCounterTransform(Get(root, "counterTransform"), name, local));
            }
            if (Has(root, "storm"))
            {
                Fields(root, "", "card", "note", "storm");
                return new(path, Text(root, "card", ""), Text(root, "note", ""), true, [], Digest(root), local,
                    Storm: ReadStorm(Get(root, "storm")));
            }
            bool loyalty = Has(root, "loyalty");
            if (Has(root, "subtypeSweep"))
            {
                const string Key = "subtypeSweep";
                Fields(root, "", "card", "note", Key);
                var item = Get(root, Key);
                Fields(item, Key, "effect", "subtype");
                Text(item, "effect", Key, "destroy");
                string subtype = Subtype(Get(item, "subtype"), Key + ".subtype");
                return new(path, Text(root, "card", ""), Text(root, "note", ""), true, [], Digest(root), local,
                    SubtypeSweep: new GoldfishSubtypeSweep(subtype));
            }
            if (Has(root, "variableSweep"))
            {
                Fields(root, "", "card", "note", "variableSweep");
                return new(path, Text(root, "card", ""), Text(root, "note", ""), true, [], Digest(root), local,
                    VariableSweep: ReadVariableSweep(Get(root, "variableSweep"), Text(root, "card", "")));
            }
            bool reanimation = Has(root, "reanimation");
            bool spellMode = Has(root, "spellMode");
            bool activation = Has(root, "activation");
            bool shuffleExile = Has(root, "shuffleExile");
            bool artifactMana = Has(root, "artifactMana");
            bool channel = Has(root, "landChannel");
            bool land = Has(root, "landEntry") || Has(root, "landTrigger") || Has(root, "landFetch") || Has(root, "landActivation") || Has(root, "landUpkeep");
            bool conditionalMana = Has(root, "conditionalMana");
            bool restrictedMana = Has(root, "restrictedMana");
            bool mana = Has(root, "manaModes");
            bool charge = Has(root, "chargeMana");
            bool ritual = Has(root, "ritual");
            bool saga = Has(root, "saga");
            bool printed = Has(root, "abilities");
            bool counterDamage = Has(root, "counterDamage");
            bool targetedSpell = Has(root, "targetedSpell");
            bool counterspell = Has(root, "counterspell");
            bool restriction = Has(root, "castingRestriction");
            bool clause = Has(root, "clause");
            Fields(root, "", conditionalMana ? ["card", "note", "enabled", "conditionalMana"]
                : restrictedMana ? ["card", "note", "enabled", "restrictedMana", "rules"]
                : counterDamage ? ["card", "note", "enabled", "counterDamage"]
                : targetedSpell ? ["card", "note", "enabled", "targetedSpell"]
                : counterspell ? ["card", "note", "enabled", "counterspell"]
                : restriction ? ["card", "note", "enabled", "castingRestriction"]
                : loyalty ? ["card", "note", "enabled", "loyalty", "rules"]
                : reanimation ? ["card", "note", "enabled", "reanimation"]
                : spellMode ? ["card", "note", "enabled", "spellMode"]
                : saga ? ["card", "note", "enabled", "saga"]
                : clause || printed ? ["card", "note", "enabled", "clause", "abilities"]
                : activation ? ["card", "note", "enabled", "artifactMana", "activation", "rules"]
                : artifactMana || shuffleExile ? ["card", "note", "enabled", "artifactMana", "shuffleExile", "rules"]
                : channel ? ["card", "note", "enabled", "landChannel"]
                : land ? ["card", "note", "enabled", "landEntry", "landTrigger", "landFetch", "landActivation", "landUpkeep"]
                : !local && (mana || charge || ritual)
                    ? ["card", "note", "enabled", "manaOracle", mana ? "manaModes" : charge ? "chargeMana" : "ritual"]
                : ["card", "note", "enabled", mana ? "manaModes" : charge ? "chargeMana" : ritual ? "ritual" : "rules"]);
            string card = Text(root, "card", "");
            bool enabled = Flag(root, "enabled", "") ?? true;
            string note = enabled || Has(root, "note") ? Text(root, "note", "") : "";
            if (counterDamage)
            {
                const string At = "counterDamage";
                var item = Get(root, At);
                Fields(item, At, local ? ["manaPerX", "addCounterCost", "damagePerCounter"]
                    : ["manaPerX", "addCounterCost", "damagePerCounter", "entryLine", "damageLine"]);
                int symbols = Count(item, "manaPerX", At, 3);
                int growth = Has(item, "addCounterCost") ? Count(item, "addCounterCost", At, 100) : 0;
                Count(item, "damagePerCounter", At, 1);
                var template = local ? GoldfishCardRules.Default.CounterDamageTemplate : null;
                string entry = template?.EntryLine ?? Text(item, "entryLine", At);
                string damage = template?.DamageLine ?? Text(item, "damageLine", At);
                return new(path, card, note, enabled, [], Digest(root), local,
                    CounterDamage: new(symbols, growth, entry, damage));
            }
            if (targetedSpell)
            {
                return new(path, card, note, enabled, [], Digest(root), local,
                    TargetedSpell: ReadTargetedSpell(Get(root, "targetedSpell"), local));
            }
            if (counterspell)
            {
                return new(path, card, note, enabled, [], Digest(root), local,
                    Counterspell: ReadCounterspell(Get(root, "counterspell")));
            }
            if (restriction)
            {
                return new(path, card, note, enabled, [], Digest(root), local,
                    CastingRestriction: ReadCastingRestriction(Get(root, "castingRestriction"), local));
            }
            var instruction = clause ? Clause(Get(root, "clause"), local) : null;
            if (clause && !printed)
            {
                return new(path, card, note, enabled, [], Digest(root), local, Clause: instruction);
            }
            if (reanimation)
            {
                return new(path, card, note, enabled, [], Digest(root), local, Reanimation: ReadReanimation(Get(root, "reanimation")));
            }
            if (spellMode)
            {
                return new(path, card, note, enabled, [], Digest(root), local, SpellMode: SpellMode(Get(root, "spellMode"), card));
            }
            if (conditionalMana)
            {
                return new(path, card, note, enabled, [], Digest(root), local,
                    ConditionalMana: ReadConditionalMana(Get(root, "conditionalMana")));
            }
            if (saga)
            {
                return new(path, card, note, enabled, [], Digest(root), local, Saga: Saga(Get(root, "saga")));
            }
            if (printed)
            {
                var abilities = Items(root, "abilities", "", (item, at) => PrintedAbility(item, at, card, local));
                ValidateLevels(abilities);
                if (clause && abilities is not [{ Effect.Kind: EffectKind.GraveyardToHand }])
                {
                    Error("abilities", "a clause may be paired with exactly one graveyardToHand ability");
                }
                if (abilities.Any(a => a.Effect.Kind is EffectKind.EquipPlaneswalker or EffectKind.EquippedCounterBonus or EffectKind.EquippedCreature))
                {
                    if (abilities.Length != 4 || !abilities.Any(a => a.Effect.Kind == EffectKind.EquippedCounterBonus)
                        || !abilities.Any(a => a.Effect.Kind == EffectKind.EquippedCreature)
                        || !abilities.Any(a => a.Effect.Kind == EffectKind.EquipPlaneswalker)
                        || !abilities.Any(a => a.Effect.Kind == EffectKind.Equip))
                    {
                        Error("abilities", "expected the counter bonus, creature grant and both printed equip costs");
                    }
                }
                else if (abilities.Any(ability => ability.Effect.Kind is EffectKind.Equip or EffectKind.EquippedHasteHexproof or EffectKind.EquippedHasteShroud)
                    && (abilities.Length != 2 || abilities.Count(a => a.Effect.Kind == EffectKind.Equip) != 1
                        || abilities.Count(a => a.Effect.Kind is EffectKind.EquippedHasteShroud or EffectKind.EquippedHasteHexproof) != 1))
                {
                    Error("abilities", "expected a matching equipment grant and equip cost");
                }
                if (abilities.Any(a => a.Effect.Kind == EffectKind.ForeshadowCounter || a.Effect.ActivationForeshadowCost > 0)
                    && (abilities.Count(a => a.Effect.Kind == EffectKind.ForeshadowCounter) != 1
                        || abilities.Count(a => a.Effect.ActivationForeshadowCost > 0) != 1))
                {
                    Error("abilities", "expected a foreshadow draw trigger and matching token activation");
                }
                if (abilities.Any(a => a.Effect.Kind == EffectKind.Harness || a.Effect.RequiresHarness)
                    && (abilities.Count(a => a.Effect.Kind == EffectKind.Harness) != 1
                        || abilities.Count(a => a.Effect.RequiresHarness) != 1))
                {
                    Error("abilities", "expected a harness activation and its matching granted trigger");
                }
                if (abilities.DistinctBy(ability => ability.Line, StringComparer.Ordinal).Count() != abilities.Length)
                {
                    Error("abilities", "each printed line must be unique");
                }
                return new(path, card, note, enabled, [], Digest(root), local, PrintedAbilities: abilities, Clause: instruction);
            }
            string? manaOracle = !local && Has(root, "manaOracle") ? Text(root, "manaOracle", "") : null;
            if (ritual)
            {
                return new(path, card, note, enabled, [], Digest(root), local,
                    Ritual: ReadRitual(Get(root, "ritual")), ManaOracle: manaOracle);
            }
            if (charge)
            {
                const string At = "chargeMana";
                var mode = Get(root, At);
                Fields(mode, At, "entersWith", "cost", "produces");
                Text(mode, "entersWith", At, "sunburst");
                Text(mode, "cost", At, "charge");
                Text(mode, "produces", At, "anyColor");
                return new(path, card, note, enabled, [], Digest(root), local, ChargeMana: true, ManaOracle: manaOracle);
            }
            if (mana)
            {
                return new(path, card, note, enabled, [], Digest(root), local,
                    DamageManaColors: ManaModes(Get(root, "manaModes")), ManaOracle: manaOracle);
            }
            if (channel)
            {
                return new(path, card, note, enabled, [], Digest(root), local, LandChannel: LandChannel(Get(root, "landChannel")));
            }
            if (land)
            {
                return new(path, card, note, enabled, [], Digest(root), local,
                    Has(root, "landEntry") ? LandEntry(Get(root, "landEntry")) : null,
                    Has(root, "landTrigger") ? LandTrigger(Get(root, "landTrigger")) : null,
                    LandFetch: Has(root, "landFetch") ? LandFetch(Get(root, "landFetch")) : null,
                    LandActivation: Has(root, "landActivation") ? LandActivation(Get(root, "landActivation"), card) : null,
                    LandUpkeep: Has(root, "landUpkeep") ? LandUpkeep(Get(root, "landUpkeep")) : null);
            }

            var restricted = restrictedMana ? ReadRestrictedMana(Get(root, "restrictedMana")) : null;
            var grant = artifactMana ? ReadArtifactMana(Get(root, "artifactMana"), local) : null;
            var activated = activation ? PrintedActivation(Get(root, "activation"), card)
                : shuffleExile ? ShuffleExile(Get(root, "shuffleExile")) : null;
            var modes = loyalty ? Items(root, "loyalty", "", LoyaltyMode) : null;
            GoldfishCardRule[] rules = (enabled && !loyalty && grant is null && activated is null && restricted is null) || Has(root, "rules")
                ? Items(root, "rules", "", (item, at) => Rule(item, at, card)) : [];
            var lines = new HashSet<string>(StringComparer.Ordinal);
            if (modes is not null)
            {
                foreach (var mode in modes)
                {
                    if (!lines.Add(mode.Line))
                    {
                        Error("loyalty", "duplicate printed loyalty ability");
                    }
                }
            }
            if (grant is not null)
            {
                lines.Add(grant.Line);
            }
            if (restricted is not null)
            {
                lines.Add(restricted.Normal);
                lines.Add(restricted.Boosted);
            }
            if (activated is not null && !lines.Add(activated.Line))
            {
                Error(activation ? "activation.line" : "shuffleExile.line", "duplicate Oracle line");
            }
            for (int i = 0; i < rules.Length; i++)
            {
                if (!lines.Add(rules[i].Line))
                {
                    Error($"rules[{i}].line", "duplicate Oracle line");
                }
            }

            return new(path, card, note, enabled, rules, Digest(root), local,
                RestrictedMana: restricted, ArtifactMana: grant, Activation: activated, Loyalty: modes);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            errors.Add($"{path} — invalid JSON: {ex.Message}");
            return null;
        }
    }

    private GoldfishRitual ReadRitual(JsonElement entry)
    {
        const string At = "ritual";
        var color = TypedChoice<ManaColor>(entry, "color", At,
            [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green, ManaColor.Colorless]);
        if (Has(entry, "untilEndOfTurn"))
        {
            Fields(entry, At, "color", "untilEndOfTurn");
            Text(entry, "untilEndOfTurn", At, "sacrificeLand");
            return new(color, 1, null, false, false, true);
        }

        bool creatures = Get(entry, "amount").ValueKind == JsonValueKind.String;
        Fields(entry, At, creatures ? ["color", "amount", "additionalCost"] : ["color", "amount", "thresholdAmount", "additionalCost"]);
        if (creatures)
        {
            Text(entry, "amount", At, "creatureCardsInGraveyard");
        }
        bool sacrifice = Has(entry, "additionalCost");
        if (sacrifice)
        {
            Text(entry, "additionalCost", At, "sacrificeCreature");
        }
        return new(color, creatures ? 1 : Count(entry, "amount", At, 100),
            Has(entry, "thresholdAmount") ? Count(entry, "thresholdAmount", At, 100) : null, creatures, sacrifice, false);
    }

    private ManaColor ManaModes(JsonElement modes)
    {
        const string At = "manaModes";
        Fields(modes, At, "safe", "damage", "colors");
        Text(modes, "safe", At, "colorless");
        Count(modes, "damage", At, 1);
        ManaColor colors = ManaColor.None;
        foreach (string name in Items(modes, "colors", At, (item, path) =>
            Choice(item, path, ["white", "blue", "black", "red", "green"])))
        {
            if (!Enum.TryParse<ManaColor>(name, ignoreCase: true, out var color))
            {
                continue;
            }
            if ((colors & color) != 0)
            {
                Error("manaModes.colors", "duplicate mana color");
            }
            colors |= color;
        }
        return colors;
    }

    private GoldfishPrintedAbility ShuffleExile(JsonElement entry)
    {
        const string At = "shuffleExile";
        Fields(entry, At, "line", "cost", "duration", "playFree");
        string line = Text(entry, "line", At);
        string cost = Text(entry, "cost", At);
        Text(entry, "duration", At, "untilEndOfTurn");
        if (Flag(entry, "playFree", At) != true)
        {
            Error(At + ".playFree", "expected true");
        }
        if (line != cost + ": Shuffle your library, then exile the top card. Until end of turn, you may play that card without paying its mana cost.")
        {
            Error(At + ".line", "expected the complete matching shuffle and free play ability");
        }

        return new(line, default, new Effect(EffectKind.ShuffleExile, Trigger.Activation, 1)
        {
            ActivationCost = ActivationMana(cost, At + ".cost"),
        });
    }

    private GoldfishPrintedAbility LandUpkeep(JsonElement entry)
    {
        const string At = "landUpkeep";
        Fields(entry, At, "line", "minimumArtifacts", "action", "count");
        string line = Text(entry, "line", At);
        Text(entry, "action", At, "gainLife");
        if (!line.StartsWith("At the beginning of your upkeep, if ", StringComparison.Ordinal)
            || line.Contains('\n') || line.Contains('\r') || line != line.Trim())
        {
            Error(At + ".line", "expected a single conditional upkeep ability");
        }
        return new(line, CardType.Land, new Effect(EffectKind.LifeGain, Trigger.TurnStart, Count(entry, "count", At, 100))
        {
            MinimumArtifacts = ArtifactThreshold(entry, At, line, upkeep: true),
        });
    }

    private GoldfishLandTrigger LandTrigger(JsonElement entry)
    {
        const string At = "landTrigger";
        string when = Text(entry, "when", At, "enters", "entersUntapped");
        if (Get(entry, "action") is { ValueKind: JsonValueKind.String } action && action.ValueEquals("graveyardToTop"))
        {
            Fields(entry, At, "when", "action", "find", "choice");
            var find = Filter(Get(entry, "find"), At + ".find", permanent: false);
            static bool HasType(GoldfishCardFilter filter) => filter.Types != default
                || (filter.Alternatives.Length > 0 && filter.Alternatives.All(HasType));

            if (!HasType(find))
            {
                Error(At + ".find", "expected an explicit type filter");
            }
            var move = new GoldfishRuleAction(GoldfishOperation.GraveyardToTop, find, Count: 1)
            {
                Choice = Text(entry, "choice", At, "accept", "decline"),
            };
            return new(when == "entersUntapped", new(At, GoldfishRuleEvent.Enters, null, [move]), null, 0);
        }
        Fields(entry, At, "when", "action", "count", "onDescendShortfall");
        GoldfishCardRule? alternative = null;
        int floor = 0;
        if (Has(entry, "onDescendShortfall"))
        {
            const string Path = "landTrigger.onDescendShortfall";
            var mode = Get(entry, "onDescendShortfall");
            Fields(mode, Path, "action", "count", "lifeAbove");
            floor = Count(mode, "lifeAbove", Path, 100);
            alternative = LandMode(mode, Path);
        }
        return new(when == "entersUntapped", LandMode(entry, At), alternative, floor);
    }

    private GoldfishCardRule LandMode(JsonElement entry, string at)
    {
        var operation = TypedChoice<GoldfishOperation>(entry, "action", at,
            [GoldfishOperation.GainLife, GoldfishOperation.Scry, GoldfishOperation.Surveil]);
        int count = Count(entry, "count", at, operation == GoldfishOperation.GainLife ? 100 : 1);
        var action = new GoldfishRuleAction(operation, Count: count)
        {
            Effect = operation == GoldfishOperation.GainLife ? new Effect(EffectKind.LifeGain, Trigger.Resolution, count) : null,
        };
        return new(at, GoldfishRuleEvent.Enters, null, [action]);
    }

    private GoldfishLandEntry LandEntry(JsonElement entry)
    {
        const string At = "landEntry";
        var entryKind = TypedChoice(entry, "condition", At, Enum.GetValues<GoldfishLandCondition>());
        string[] fields = entryKind switch
        {
            GoldfishLandCondition.PayLife => ["condition", "count", "lifeFloor"],
            GoldfishLandCondition.MinimumTypedLands => ["condition", "count", "types"],
            GoldfishLandCondition.RevealLand => ["condition", "types"],
            GoldfishLandCondition.LegendaryCreature => ["condition"],
            _ => ["condition", "count"],
        };
        Fields(entry, At, fields);
        int count = fields.Contains("count") ? Count(entry, "count", At, 100) : 0;
        int floor = fields.Contains("lifeFloor") ? Count(entry, "lifeFloor", At, 100) : 0;
        ManaColor types = ManaColor.None;
        if (fields.Contains("types"))
        {
            foreach (string type in Items(entry, "types", At, (item, path) =>
                Choice(item, path, ["Plains", "Island", "Swamp", "Mountain", "Forest"])))
            {
                ManaColor color = GoldfishOracle.LandTypes(type);
                if ((types & color) != 0)
                {
                    Error("landEntry.types", "duplicate land type");
                }
                types |= color;
            }
        }
        return new(entryKind, count, types, floor);
    }

    // Embedded reading arrays are compiler inputs only. Do not extend the public or local reading contract.
    private Definition ReadShipped(JsonElement root)
    {
        if (root.GetArrayLength() != 1)
        {
            throw new FormatException("Expected exactly one shipped reading.");
        }

        var reading = GoldfishReadingReader.ReadEntry(root[0], "$[0]", 0, shipped: true);
        string line = GoldfishCardProfiler.RuleLine(reading.Line);
        if (reading.Outcome != GoldfishReadingOutcome.Effects || line.Length == 0 || reading.Card.Length == 0
            || reading.Effects is not [var effect])
        {
            throw new FormatException("Expected one exact effect for a named card and printed line.");
        }

        var when = (effect.Kind, effect.Trigger) switch
        {
            (EffectKind.SpellsCostLess or EffectKind.TeamPump, Trigger.Continuous) => GoldfishRuleEvent.Continuous,
            (EffectKind.Food, Trigger.Resolution) => GoldfishRuleEvent.Enters,
            _ => throw new FormatException("Unsupported shipped effect or trigger."),
        };
        var action = new GoldfishRuleAction(GoldfishOperation.ShippedEffect) { Effect = effect };
        var rule = new GoldfishCardRule(line, when, null, [action]);
        return new(path, reading.Card, reading.Line, true, [rule], Digest(root), false);
    }

    internal static string Digest(JsonElement root)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteCanonical(root, writer);
        }

        return Convert.ToHexString(SHA256.HashData(buffer.ToArray()));
    }

    private GoldfishCardRule Rule(JsonElement element, string at, string card)
    {
        var when = TypedChoice(element, "when", at, Enum.GetValues<GoldfishRuleEvent>());
        Fields(element, at, when switch
        {
            GoldfishRuleEvent.CastSpell => ["line", "when", "controller", "spell", "do"],
            GoldfishRuleEvent.OtherCreatureEnters => ["line", "when", "controller", "do"],
            GoldfishRuleEvent.SpellResolution => ["line", "when", "do", "flashback"],
            GoldfishRuleEvent.OpponentCastsSpell => ["line", "when", "scope", "do"],
            _ => ["line", "when", "do"],
        });
        string rawLine = Text(element, "line", at);
        bool attack = when is GoldfishRuleEvent.NonSubtypeAttacks or GoldfishRuleEvent.SelfAttacks;
        var actions = Items(element, "do", at, (action, where) => attack
            ? AttackEntry(action, where, when, rawLine, card)
            : Action(action, where, when, rawLine, card));
        bool protects = actions.Any(action => action.Action == GoldfishOperation.ProtectPermanents);
        bool createsToken = actions.Any(action => action.Token is not null);
        string line = createsToken ? GoldfishReadingReader.NormalizeLine(rawLine) : GoldfishCardProfiler.RuleLine(rawLine);
        if (line.Length == 0)
        {
            Error($"{at}.line", "expected printed ability text");
        }

        var spell = when == GoldfishRuleEvent.CastSpell ? Filter(Get(element, "spell"), $"{at}.spell", false, spell: true) : null;
        bool fixedSpell = actions.Any(a => a.Action is GoldfishOperation.CopyNextSpell or GoldfishOperation.BottomAndDraw
            or GoldfishOperation.ExchangeHand or GoldfishOperation.Mill);
        if (actions.Length > 1 && (attack || createsToken || protects || fixedSpell || when is GoldfishRuleEvent.ManaAbility or GoldfishRuleEvent.OtherCreatureEnters
            or GoldfishRuleEvent.CreatureDealsCombatDamageToYou or GoldfishRuleEvent.SecondCardDrawn
            or GoldfishRuleEvent.OpponentDrawStep or GoldfishRuleEvent.ArtifactEnters
            or GoldfishRuleEvent.CastOrCopyInstantOrSorcery or GoldfishRuleEvent.OpponentCastsSpell))
        {
            Error($"{at}.do", "expected exactly one action");
        }

        // A draw can dispatch more search or second-draw reactions before control returns.
        if (when is GoldfishRuleEvent.OpponentSearchesLibrary or GoldfishRuleEvent.OpponentDrawsSecondCard
            && actions.Length > 1 && Array.Exists(actions[..^1], action => action.Action == GoldfishOperation.Draw))
        {
            Error($"{at}.do", "draw must be the last action in an opponent search or second-draw rule");
        }

        string? flashback = null;
        if (Has(element, "flashback"))
        {
            flashback = Text(element, "flashback", at);
            if (actions is not [{ Action: GoldfishOperation.ExchangeHand or GoldfishOperation.CopyNextSpell }] || flashback.Length == 0
                || !Regex.IsMatch(flashback, @"\A(?:\{(?:0|[1-9][0-9]?)\})?(?:\{[WUBRGC]\}){0,10}\z"))
            {
                Error(at + ".flashback", "expected a fixed mana cost on an exchange or next-spell copy rule");
            }
        }

        return new(line, when, spell, Array.AsReadOnly(actions))
        {
            Flashback = flashback,
            Controller = when switch
            {
                GoldfishRuleEvent.CastSpell when !Has(element, "controller") => "you",
                GoldfishRuleEvent.CastSpell or GoldfishRuleEvent.OtherCreatureEnters =>
                    Text(element, "controller", at, "any", "opponent", "you"),
                _ => null,
            },
            Scope = when == GoldfishRuleEvent.OpponentCastsSpell ? Text(element, "scope", at, "any", "noncreature", "firstNoncreatureEachTurn") : null,
        };
    }

    private GoldfishRuleAction Action(JsonElement item, string at, GoldfishRuleEvent when, string line, string card)
    {
        var name = TypedChoice<GoldfishOperation>(item, "action", at, when switch
        {
            GoldfishRuleEvent.SpellResolution => [GoldfishOperation.LookAtTop, GoldfishOperation.Proliferate,
                GoldfishOperation.ProtectPermanents, GoldfishOperation.CopyNextSpell, GoldfishOperation.BottomAndDraw, GoldfishOperation.ExchangeHand],
            GoldfishRuleEvent.Enters => [GoldfishOperation.SearchLibrary, GoldfishOperation.LookAtTop, GoldfishOperation.Mill,
                GoldfishOperation.CreateToken, GoldfishOperation.GainLife, GoldfishOperation.Draw],
            GoldfishRuleEvent.CastSpell => [GoldfishOperation.AddPowerCounters, GoldfishOperation.AddSourceCounters, GoldfishOperation.Draw],
            GoldfishRuleEvent.CreatureDealsCombatDamageToYou => [GoldfishOperation.SacrificeToken],
            GoldfishRuleEvent.ManaAbility => [GoldfishOperation.TapArtifactsForMana, GoldfishOperation.TapWithCreatureForMana],
            GoldfishRuleEvent.Continuous => [GoldfishOperation.GrantIndestructible, GoldfishOperation.AddPowerPerArtifact],
            GoldfishRuleEvent.OtherCreatureEnters => [GoldfishOperation.GainLife, GoldfishOperation.Draw],
            GoldfishRuleEvent.ArtifactEnters => [GoldfishOperation.AddSourceCounters],
            GoldfishRuleEvent.SecondCardDrawn => [GoldfishOperation.AddPowerCounters],
            GoldfishRuleEvent.OpponentDrawStep => [GoldfishOperation.Draw],
            GoldfishRuleEvent.CastOrCopyInstantOrSorcery => [GoldfishOperation.Draw, GoldfishOperation.GainLife,
                GoldfishOperation.CreateToken, GoldfishOperation.DamageOpponent],
            GoldfishRuleEvent.OpponentSearchesLibrary => [GoldfishOperation.Draw, GoldfishOperation.GainLife,
                GoldfishOperation.CreateToken, GoldfishOperation.AddSourceCounters],
            GoldfishRuleEvent.OpponentDrawsSecondCard => [GoldfishOperation.Draw, GoldfishOperation.GainLife,
                GoldfishOperation.CreateToken],
            GoldfishRuleEvent.OpponentCastsSpell => [GoldfishOperation.DrawUnlessPaid, GoldfishOperation.DrainCaster,
                GoldfishOperation.Recruit, GoldfishOperation.Draw, GoldfishOperation.GainLife, GoldfishOperation.CreateToken],
            _ => [],
        });

        switch (name)
        {
            case GoldfishOperation.SacrificeToken:
                Fields(item, at, "action", "token");
                return new(name, Count: 1)
                {
                    Resource = TypedChoice(item, "token", at, Enum.GetValues<GoldfishTokenType>()),
                };
            case GoldfishOperation.TapWithCreatureForMana:
                Fields(item, at, "action");
                return new(name);
            case GoldfishOperation.TapArtifactsForMana:
                Fields(item, at, "action", "subtype", "count");
                return new(name, Count: Count(item, "count", at, 100))
                {
                    Resource = TypedChoice(item, "subtype", at, new[] { GoldfishTokenType.Food, GoldfishTokenType.Clue, GoldfishTokenType.Blood }),
                };
            case GoldfishOperation.AddPowerPerArtifact:
            case GoldfishOperation.DrainCaster:
                Fields(item, at, "action", "count");
                return new(name, Count: Count(item, "count", at, 100));
            case GoldfishOperation.Recruit:
                Fields(item, at, "action");
                return new(name);
            case GoldfishOperation.CreateToken when when != GoldfishRuleEvent.Enters:
                Fields(item, at, "action", "token", "count");
                return new(name, Count: Count(item, "count", at, 100))
                {
                    Resource = TypedChoice(item, "token", at, new[] { GoldfishTokenType.Treasure, GoldfishTokenType.Food }),
                };
            case GoldfishOperation.CreateToken:
                Fields(item, at, "action", "token");
                return new(name)
                {
                    Token = ScalingToken(item, "token", at),
                };
            case GoldfishOperation.SearchLibrary:
                Fields(item, at, "action", "find", "to");
                var find = Filter(Get(item, "find"), $"{at}.find", false);
                string destination = Text(item, "to", at, "hand", "battlefieldTapped");
                if (destination == "battlefieldTapped" && !find.LandsOnly)
                {
                    Error($"{at}.find", "battlefieldTapped requires a land type or land subtype filter");
                }
                return new(name, find, destination);
            case GoldfishOperation.ProtectPermanents:
                Fields(item, at, "action", "grants", "duration");
                Text(item, "duration", at, "untilEndOfTurn");
                var grants = Items(item, "grants", at, (value, field) =>
                    Choice(value, field, ["hexproof", "indestructible"]));
                if (grants is not ["hexproof", "indestructible"])
                {
                    Error(at + ".grants", "expected hexproof and indestructible in printed order");
                }
                if (line != $"Permanents you control gain {string.Join(" and ", grants)} until end of turn.")
                {
                    Error(at, "expected the matching permanent protection instruction");
                }
                return new(name);
            case GoldfishOperation.ExchangeHand:
                Fields(item, at, "action", "count", "scope", "choice", "damageToAcceptingOpponents");
                Text(item, "scope", at, "eachPlayer");
                Text(item, "choice", at, "netGain");
                int exchange = Count(item, "count", at, 100);
                int damage = Has(item, "damageToAcceptingOpponents") ? Count(item, "damageToAcceptingOpponents", at, 100) : 0;
                if (GoldfishOracle.HandExchangeCount(line, card, damage) != exchange)
                {
                    Error(at, "expected a matching optional hand exchange for each player");
                }
                return new(name, Count: exchange) { DamageToAcceptingOpponents = damage };
            case GoldfishOperation.CopyNextSpell:
            case GoldfishOperation.BottomAndDraw:
            case GoldfishOperation.Proliferate:
                Fields(item, at, "action");
                return new(name);
            case GoldfishOperation.Mill:
                Fields(item, at, "action", "count", "permission");
                Count(item, "count", at, 1);
                Text(item, "permission", at, "playThisTurn");
                return new(name, Count: 1);
            case GoldfishOperation.LookAtTop:
                return LookAtTop(item, at, when == GoldfishRuleEvent.SpellResolution);
            case GoldfishOperation.AddSourceCounters:
                Fields(item, at, "action", "counter", "count");
                return new(name, Count: Count(item, "count", at, 100))
                {
                    Counter = TypedChoice<GoldfishSourceCounter>(item, "counter", at, when == GoldfishRuleEvent.OpponentSearchesLibrary
                        ? [GoldfishSourceCounter.Power] : Enum.GetValues<GoldfishSourceCounter>()),
                };
            case GoldfishOperation.DamageOpponent:
                Fields(item, at, "action", "count");
                return new(name, Count: Count(item, "count", at, 100));
            case GoldfishOperation.AddPowerCounters when when == GoldfishRuleEvent.SecondCardDrawn:
                Fields(item, at, "action", "count", "target");
                Text(item, "target", at, "ownCreature");
                int counters = Count(item, "count", at, 100);
                return new(GoldfishOperation.ShippedEffect, Count: counters)
                {
                    Effect = new Effect(EffectKind.TargetCreatureCounter, Trigger.SecondCardDrawn, counters),
                };
            case GoldfishOperation.AddPowerCounters:
                Fields(item, at, "action", "count", "target");
                Text(item, "target", at, "strongestOwnCreature");
                return new(name, Count: Count(item, "count", at, 100));
            case GoldfishOperation.GainLife:
            case GoldfishOperation.Draw:
                Fields(item, at, "action", "count", "choice");
                int count = Count(item, "count", at, 100);
                var trigger = when switch
                {
                    GoldfishRuleEvent.OtherCreatureEnters => Trigger.OtherCreatureEnters,
                    GoldfishRuleEvent.CastSpell => Trigger.SpellCast,
                    GoldfishRuleEvent.CastOrCopyInstantOrSorcery => Trigger.InstantOrSorceryCast,
                    GoldfishRuleEvent.OpponentCastsSpell => Trigger.OpponentCastsSpell,
                    _ => Trigger.Resolution,
                };
                return new(name, Count: count)
                {
                    Effect = new Effect(name == GoldfishOperation.Draw ? EffectKind.Draw : EffectKind.LifeGain, trigger, count),
                    Choice = Text(item, "choice", at, "required", "accept", "decline"),
                };
            case GoldfishOperation.DrawUnlessPaid:
                Fields(item, at, "action", "cost", "choice");
                var cost = Get(item, "cost");
                bool sourcePower = cost.ValueKind == JsonValueKind.String && cost.ValueEquals("sourcePower");
                return new(name, Count: sourcePower ? 0 : Count(item, "cost", at, 100))
                {
                    SourcePower = sourcePower,
                    Choice = Text(item, "choice", at, "required", "accept", "decline"),
                };
            case GoldfishOperation.GrantIndestructible:
                Fields(item, at, "action", "to");
                return new(name, Recipient: Filter(Get(item, "to"), $"{at}.to", true));
            case GoldfishOperation.Invalid:
                // TypedChoice already reported the unsupported operation at its field path.
                return new(name);
            default:
                throw new InvalidOperationException($"No reader for {name}.");
        }
    }

    private GoldfishRuleAction LookAtTop(JsonElement item, string at, bool spell)
    {
        Fields(item, at, spell
            ? ["action", "find", "count", "pick", "take", "rest", "exileToPlay"]
            : ["action", "find", "count", "pick", "take", "rest"]);
        Text(item, "pick", at, "first");
        Count(item, "take", at, 1);
        int limit = Count(item, "count", at, 100);
        bool ordered = Text(item, "rest", at, spell ? ["bottomRandom", "bottom"] : ["bottomRandom"]) == "bottom";
        var selector = Get(item, "find");
        bool any = spell && selector.ValueKind == JsonValueKind.String && selector.GetString() == "any";
        bool exile = Has(item, "exileToPlay");
        if (exile)
        {
            Count(item, "exileToPlay", at, 1);
            if (!any || !ordered || limit < 3)
            {
                Error($"{at}.exileToPlay", "requires at least three cards, find any and rest bottom");
            }
        }
        return new(GoldfishOperation.LookAtTop, any ? null : Filter(selector, $"{at}.find", false), Count: limit)
        {
            BottomInOrder = ordered,
            ExileToPlay = exile,
        };
    }

    private GoldfishCardFilter Filter(JsonElement element, string at, bool permanent, bool spell = false,
        bool? parentNoncreature = null)
    {
        Fields(element, at, permanent
            ? ["types", "supertypes", "subtypes", "anyOf", "tapped", "excludeSource"]
            : spell ? ["types", "supertypes", "subtypes", "anyOf", "noncreature"]
            : ["types", "supertypes", "subtypes", "anyOf"]);
        CardType types = default;
        foreach (string type in Names("types", "artifact", "land", "creature", "spacecraft", "instant", "sorcery"))
        {
            types |= type switch
            {
                "artifact" => CardType.Artifact,
                "instant" => CardType.Instant,
                "sorcery" => CardType.Sorcery,
                "land" => CardType.Land,
                "spacecraft" => CardType.Spacecraft,
                "creature" => CardType.Creature,
                _ => default,
            };
        }

        string[] supertypes = Names("supertypes", "basic", "legendary");
        string[] subtypes = Has(element, "subtypes") ? Items(element, "subtypes", at, Subtype) : [];
        bool? noncreature = spell ? Flag(element, "noncreature", at) : null;
        bool? constraint = types.HasFlag(CardType.Creature) ? false : parentNoncreature;
        if ((noncreature.HasValue && constraint.HasValue && noncreature != constraint)
            || (parentNoncreature == true && types.HasFlag(CardType.Creature)))
        {
            Error($"{at}.noncreature", "a creature filter cannot also require a noncreature");
        }

        GoldfishCardFilter[] alternatives = Has(element, "anyOf")
            ? Items(element, "anyOf", at, (child, where) => Filter(child, where, permanent, spell, noncreature ?? constraint)) : [];
        return new(types, supertypes.Contains("basic"), supertypes.Contains("legendary"), subtypes,
            Flag(element, "tapped", at), Flag(element, "excludeSource", at) ?? false, alternatives)
        {
            Noncreature = noncreature,
        };

        string[] Names(string key, params string[] allowed) => Has(element, key)
            ? Items(element, key, at, (value, where) => Choice(value, where, allowed)) : [];
    }

    private string Subtype(JsonElement field, string at)
    {
        string value = Choice(field, at, []);
        if (value.Length > 0 && (!char.IsLetter(value[0]) || !char.IsLetter(value[^1])
            || value.Any(c => !char.IsLetter(c) && c is not ('-' or '\'' or '’'))))
        {
            Error(at, "expected one printed subtype, such as goblin or assembly-worker");
        }

        return value;
    }

    private void Fields(JsonElement element, string at, params string[] allowed)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.EnumerateObject().Any())
        {
            Error(at, "expected a nonempty object");
            return;
        }

        var names = new HashSet<string>();
        foreach (JsonProperty property in element.EnumerateObject())
        {
            string field = $"{at}.{property.Name}";
            if (!names.Add(property.Name))
            {
                Error(field, "duplicate field");
            }
            if (!allowed.Contains(property.Name))
            {
                Error(field, "unknown field");
            }
        }
    }

    private GoldfishCardStorm ReadStorm(JsonElement item)
    {
        const string At = "storm";
        Text(item, "line", At, "Storm");
        if (Text(item, "effect", At, "proliferate", "targetPlayerLosesLife") == "proliferate")
        {
            Fields(item, At, "line", "effect", "effectLine");
            return new(Text(item, "effectLine", At, "Proliferate."));
        }

        Fields(item, At, "line", "effect", "effectLine", "count", "gain", "chooseNewTargets");
        if (Flag(item, "chooseNewTargets", At) != true)
        {
            Error(At + ".chooseNewTargets", "expected true for targeted storm");
        }
        int loss = Count(item, "count", At, 100);
        int gain = Count(item, "gain", At, 100);
        return new(Text(item, "effectLine", At, $"Target player loses {loss} life and you gain {gain} life."), loss, gain);
    }

    private GoldfishCardVariableSweep ReadVariableSweep(JsonElement item, string name)
    {
        const string At = "variableSweep";
        Fields(item, At, "costLine", "additionalCost", "effectLine", "effect", "maxX");
        var cost = TypedChoice<GoldfishVariableCost>(item, "additionalCost", At,
            [GoldfishVariableCost.DiscardCards, GoldfishVariableCost.PayLife]);
        var effect = TypedChoice<GoldfishSweepEffect>(item, "effect", At,
            [GoldfishSweepEffect.DamageEachCreatureAndPlayer, GoldfishSweepEffect.WeakenAllCreatures]);
        string costLine = Text(item, "costLine", At, cost == GoldfishVariableCost.PayLife
            ? "As an additional cost to cast this spell, pay X life."
            : "As an additional cost to cast this spell, discard X cards.");
        string effectLine = Text(item, "effectLine", At, effect == GoldfishSweepEffect.WeakenAllCreatures
            ? "All creatures get -X/-X until end of turn."
            : $"{name} deals X damage to each creature and each player.");
        return new(costLine, effectLine, cost, effect, Count(item, "maxX", At, 100));
    }

    private T[] Items<T>(JsonElement obj, string key, string at, Func<JsonElement, string, T> parse)
    {
        var array = Get(obj, key);
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() == 0)
        {
            Error($"{at}.{key}", "expected a nonempty array");
            return [];
        }

        return array.EnumerateArray().Select((item, i) => parse(item, $"{at}.{key}[{i}]".TrimStart('.'))).ToArray();
    }

    private static JsonElement Get(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var field) ? field : default;

    private static bool Has(JsonElement obj, string key) => Get(obj, key).ValueKind != JsonValueKind.Undefined;

    private bool? Flag(JsonElement obj, string key, string at)
    {
        var field = Get(obj, key);
        if (field.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }
        if (field.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return field.GetBoolean();
        }

        Error($"{at}.{key}", "expected true or false");
        return null;
    }

    private int Count(JsonElement obj, string key, string at, int max)
    {
        var field = Get(obj, key);
        if (field.ValueKind == JsonValueKind.Number && field.TryGetInt32(out int count) && count > 0 && count <= max)
        {
            return count;
        }

        Error($"{at}.{key}", max == 1 ? "expected 1" : $"expected an integer from 1 to {max}");
        return 0;
    }

    // The JSON vocabulary is strict camel case. Only the listed operations can bind to this event.
    private T TypedChoice<T>(JsonElement obj, string key, string at, T[] allowed) where T : struct, Enum
    {
        var names = Array.ConvertAll(allowed, RuleName);
        int index = Array.IndexOf(names, Text(obj, key, at, names));
        return index >= 0 ? allowed[index] : default;
    }

    internal static string RuleName<T>(T value) where T : struct, Enum =>
        JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    private string Text(JsonElement obj, string key, string at, params string[] allowed) =>
        Choice(Get(obj, key), $"{at}.{key}", allowed);

    private string Choice(JsonElement field, string at, string[] allowed)
    {
        if (field.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(field.GetString()))
        {
            Error(at, "expected nonempty text");
            return "";
        }

        string value = field.GetString()!;
        if (allowed.Length > 0 && !allowed.Contains(value))
        {
            Error(at, $"unknown value \"{value}\". Allowed values are {string.Join(", ", allowed)}");
        }

        return value;
    }

    private void Error(string at, string message) => errors.Add($"{path} {at.TrimStart('.')} — {message}.");

    // Object order is immaterial. In particular, never sort ordered action sequences.
    private static void WriteCanonical(JsonElement element, Utf8JsonWriter writer)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(property.Value, writer);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonical(item, writer);
                }
                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }
}
