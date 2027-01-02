using System.Text.RegularExpressions;
using DeckFlow.Core.Analysis;
using DeckFlow.Core.Manabase;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using SourceColor = DeckFlow.Core.Manabase.ManaColor;
using ColorMask = DeckFlow.Core.Goldfish.GoldfishCard.ManaColor;

namespace DeckFlow.Core.Goldfish;

/// <summary>Builds gameplay profiles from resolved and unresolved deck entries.</summary>
public static partial class GoldfishCardProfiler
{
    internal const string TappedEntryLine = "Creatures your opponents control enter tapped.";

    private static readonly Regex FirstTapUntap = Pattern(
        @"(?:^|[.!?\n])\s*Whenever a creature you control becomes tapped during your turn, if it['’]s the first time that creature has become tapped this turn, untap it(?:\.(?=\s|$)|$)");
    private static readonly Regex CounterMultiplier = Pattern(
        @"(?:^|[.!?\n])\s*If one or more counters would be put on a creature, Spacecraft, or Planet you control, twice that many of each of those kinds of counters are put on it instead(?:\.(?=\s|$)|$)");
    private static readonly Regex TapCounterBonus = Pattern(
        @"(?:^|[.!?\n])\s*Whenever (?<subject>[^.!?\r\n]+?) becomes tapped, until end of turn, if one or more counters would be put on a permanent you control, that many plus one of each of those kinds of counters are put on that permanent instead(?:\.(?=\s|$)|$)");
    private static readonly Regex FreeWithCommander = Pattern(
        @"(?:^|[.!?\n])\s*If you control a commander, you may cast this spell without paying its mana cost(?:\.(?=\s|$)|$)");
    private static readonly Regex QuotedOrReminder = Pattern(
        @"""[^""]{0,2000}""|“[^”]{0,2000}”|\([^()]{0,1000}\)");
    private static readonly Regex Signet = Pattern(
        @"(?:^|\n)\s*\{(?<cost>[0-9]{1,3})\}, \{T\}: add (?<mana>(?:\{[WUBRGC]\})+)\.");
    private static readonly Regex SacrificeForMana = Pattern(
        @"(?:^|\n)\s*\{T\}, sacrifice this artifact: add one mana of any color\.");

    private static readonly Regex OwnTapMana = Pattern(
        @"(?:^|\n)\s*\{T\}:\s*add\b");
    private static readonly Regex BoardProtection = Pattern(
        @"\b(?:ward|hexproof|shroud|indestructible|protection from)\b");
    private static readonly Regex TapAbility = Pattern(
        @"\{T\}[^:\n]{0,100}:");
    private static readonly Regex InstantTargetProtection = Pattern(
        @"\b(?:gain(?:s)?|have|has)\b[^.\n]{0,100}\b(?:hexproof|shroud|protection)\b|\bphases? out\b");
    private static readonly Regex InstantDestroyProtection = Pattern(
        @"\b(?:gain(?:s)?|have|has)\b[^.\n]{0,100}\bindestructible\b");
    private static readonly Regex Unblockable = Pattern(
        @"(?:^|\n)this creature can['’]t be blocked\.");
    private static readonly Regex OtherEvasion = Pattern(
        @"\b(?:menace|shadow|fear|intimidate|skulk|horsemanship)\b");

    /// <summary>Profiles the deck and expands library and commander quantities.</summary>
    /// <param name="entries">Deck entries. An unresolved card has a name and no type data.</param>
    /// <param name="combos">Winning combos identified by the caller, when available.</param>
    /// <param name="cardRules">The rules snapshot for this run. Defaults to the embedded cards.</param>
    public static GoldfishDeck Profile(IEnumerable<DeckCardEntry> entries, IReadOnlyList<GoldfishCombo>? combos = null,
        GoldfishCardRules? cardRules = null)
    {
        cardRules ??= GoldfishCardRules.Default;
        DeckCardEntry[] deckEntries = entries.ToArray();
        var (commanders, library) = ProfileCards(deckEntries, cardRules);
        return new GoldfishDeck(commanders, library, combos ?? Array.Empty<GoldfishCombo>(), cardRules);
    }

    // Author validation can profile an arbitrary Oracle pool without constructing a playable deck.
    internal static (List<GoldfishCard> Commanders, List<GoldfishCard> Library) ProfileCards(
        DeckCardEntry[] deckEntries, GoldfishCardRules cardRules)
    {
        cardRules.CheckIdentities(deckEntries);
        IReadOnlyList<CardFact> facts = ScryfallCardFactMapper.ToCardFacts(deckEntries);
        ManabaseDeck manabase = ManabaseClassifier.Classify(facts);
        var lands = manabase.Sources.Where(source => source.IsLand)
            .ToLookup(source => source.Name, StringComparer.OrdinalIgnoreCase);
        var rituals = manabase.OneShots.Where(ritual => ritual.Condition == OneShotManaCondition.None)
            .ToLookup(ritual => ritual.Name, StringComparer.OrdinalIgnoreCase);

        var commanders = new List<GoldfishCard>();
        var library = new List<GoldfishCard>();
        var profiles = new Dictionary<ScryfallCardData, GoldfishCard>();
        int index = 0;
        foreach (DeckCardEntry entry in deckEntries)
        {
            CardFact fact = facts[index++];
            if (!profiles.TryGetValue(entry.Card, out GoldfishCard? profile))
            {
                profile = BuildCard(fact, entry.Card, lands[fact.Name].FirstOrDefault(),
                    rituals[fact.Name].FirstOrDefault(), cardRules);
                profiles.Add(entry.Card, profile);
            }

            (entry.IsCommander ? commanders : library).AddRange(Enumerable.Repeat(profile, entry.Quantity));
        }

        return (commanders, library);
    }

    /// <summary>Builds the simulator card profile and classifies its Oracle lines.</summary>
    private static GoldfishCard BuildCard(CardFact fact, ScryfallCardData card, ManaSource? land, OneShotMana? ritual,
        GoldfishCardRules cardRules)
    {
        string type = fact.TypeLine.Split('—')[0];
        int subtypeStart = fact.TypeLine.IndexOf('—');
        string[] subtypes = subtypeStart >= 0
            ? fact.TypeLine[(subtypeStart + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries) : [];
        CardType types = GoldfishOracle.Types(type);
        if (fact.TypeLine.Contains('—'))
        {
            types |= GoldfishOracle.Types(fact.TypeLine.Split('—')[1])
                & (CardType.Aura | CardType.Equipment | CardType.Spacecraft);
        }
        bool isLand = types.HasFlag(CardType.Land);
        bool hasLandFace = isLand || fact.HasLandFace;
        bool creature = types.HasFlag(CardType.Creature);
        bool spacecraft = types.HasFlag(CardType.Spacecraft);
        bool permanent = isLand || creature || spacecraft || types.HasFlag(CardType.Artifact)
            || types.HasFlag(CardType.Enchantment) || HasWord(type, "Planeswalker") || HasWord(type, "Battle");
        string text = QuotedOrReminder.Replace(fact.FrontOracleText, "");
        Cost? cyclingCost = FirstPayableCost(text, GoldfishOracle.Cycling);
        int counterMultiplier = permanent && CounterMultiplier.IsMatch(text) ? 2 : 1;
        Cost? warpCost = counterMultiplier > 1 ? FirstPayableCost(text, GoldfishOracle.Warp) : null;
        string keywords = string.Join(", ", card.Keywords ?? Array.Empty<string>());
        string keywordLines = keywords + "\n" + string.Join("\n", text.Split('\n')
            .Select(line => spacecraft && GoldfishStation.TryTier(line.Trim(), out _, out string tierText) ? tierText : line)
            .Where(line => !line.Contains('.') && !line.Contains(':') && line.Length <= 80));
        bool spellIsInstant = types.HasFlag(CardType.Instant);
        bool counterspell = DeckStatClassifier.IsCounterspellCard(text);
        // A choice of creature groups cannot fall back to a generic clear when the rule is absent or stale.
        bool sweeper = DeckStatClassifier.IsBoardWipeCard(text)
            && !(text.StartsWith("Choose one —", StringComparison.Ordinal)
                && text.Contains("• Destroy all non-", StringComparison.Ordinal));
        string[] frontLines = OracleLines(text);
        bool powerFromLandNames = creature && (card.Power ?? card.CardFaces?.FirstOrDefault()?.Power) == "*"
            && frontLines.Any(line => GoldfishOracle.LandNamePower.IsMatch(line));
        int tokenLine = RestoreTokenLine(cardRules, fact.Name, fact.FrontOracleText, frontLines);
        var abilities = GoldfishOracle.Abilities(frontLines, fact.Name, spacecraft, permanent, cardRules).ToArray();
        if (tokenLine >= 0)
        {
            // The generic parser would otherwise read only the 0/0 prefix and make a second token.
            abilities = Array.FindAll(abilities, ability => ability.LineIndex != tokenLine);
        }
        var (searchAbility, searchTiming, searchCharge, searchLine) = GoldfishOracle.FindSearch(abilities);
        var (toBattlefield, toHand, tapped, basicsOnly, searchedTypes) =
            searchTiming == Trigger.Resolution && searchCharge == 0 ? GoldfishOracle.LandRamp(searchAbility) : default;
        Tutor? search = toBattlefield + toHand > 0 ? null : GoldfishOracle.Search(searchAbility, searchTiming, searchCharge);
        Cost castingCost = GoldfishCostParser.Parse(fact.ManaCost);
        bool hasXCost = fact.ManaCost?.Contains("{X}", StringComparison.OrdinalIgnoreCase) == true;
        IReadOnlyList<Effect> effects = GoldfishOracle.Effects(abilities, fact.Name, hasXCost,
            out IReadOnlyList<int> effectLineIndexes, out var reads, cardRules, out int? clauseLine);
        var printedAbilities = cardRules.ProfileAbilities(fact.Name, frontLines);
        // Position under a Class level changes the ability's meaning. A set of matching lines is insufficient.
        bool classMatches = !printedAbilities.Any(a => a.Effect.Kind == EffectKind.GainLevel)
            || (subtypes.Contains("Class") && frontLines.SequenceEqual(printedAbilities.Select(a => a.Line)));
        bool printedAbilitiesBound = classMatches && GoldfishCounterEngineCards.Read(printedAbilities,
            types, frontLines, fact.FrontOracleText, ref effects, ref effectLineIndexes, reads, fact.ManaCost);
        bool hasRalReturn = GoldfishRal.Read(card, frontLines, ref effects, ref effectLineIndexes, reads);
        if (search is not null || toBattlefield + toHand > 0)
        {
            if (!reads.TryGetValue(searchLine, out var spans))
            {
                reads.Add(searchLine, spans = new());
            }

            spans.Add((searchAbility.Index, searchAbility.Index + searchAbility.Length));
        }

        foreach (var ability in abilities)
        {
            if (!reads.TryGetValue(ability.LineIndex, out var spans))
            {
                continue;
            }

            int prefixLength = frontLines[ability.LineIndex].Length - ability.Text.Length;
            for (int index = 0; index < spans.Count; index++)
            {
                var (start, end) = spans[index];
                spans[index] = (start == 0 ? 0 : start + prefixLength, end + prefixLength);
            }
        }
        bool AttackGrant(string line) => cardRules.GrantsAttackerProtection(fact.Name, line);
        bool grantsProtection = permanent && text.Contains("indestructible", StringComparison.OrdinalIgnoreCase)
            && frontLines.Any(AttackGrant);
        string protectionText = grantsProtection ? string.Join("\n", frontLines.Where(line => !AttackGrant(line))) : text;
        bool boardProtection = permanent && (BoardProtection.IsMatch(keywordLines)
            || DeckStatClassifier.IsProtectionCard(fact.Name, protectionText));
        ColorMask colors = fact.ProducedMana.Aggregate(ColorMask.None,
            (mask, symbol) => mask | GoldfishCostParser.Color(symbol));
        Mana permanentMana = !isLand && permanent && colors != ColorMask.None && OwnTapMana.IsMatch(text)
            ? new Mana(colors, text == fact.OracleText ? fact.ManaAmount : ManaProductionAmount.Parse(text))
            : default;
        // ProducedMana is the union of every face and tier. A disabled or uncharged
        // variable mode must not turn an ordinary colorless tap into five-color mana.
        if (spacecraft && (cardRules.HasChargeOutputDefinition(fact.Name) || frontLines.Any(static line =>
            (GoldfishStation.TryTier(line, out _, out string tier) ? tier : line).StartsWith("{T}: Add X mana ", StringComparison.Ordinal))))
        {
            permanentMana = default;
            foreach (string line in frontLines)
            {
                Match basic = Regex.Match(line, @"^\{T\}: Add (?<pips>(?:\{C\})+)\.$");
                if (basic.Success)
                {
                    permanentMana = new Mana(ColorMask.Colorless, basic.Groups["pips"].Length / 3);
                    break;
                }
            }
        }
        // ProducedMana combines restricted and unrestricted modes. Bind them only after
        // the printed abilities have passed the ordinary ownership checks.
        if (cardRules.HasConditionalManaDefinition(fact.Name) || cardRules.HasCounterTransformDefinition(fact.Name))
        {
            permanentMana = default;
        }

        Match signet = Signet.Match(text);
        if (!isLand && permanent && signet.Success)
        {
            int amount = signet.Groups["mana"].Length / 3
                - int.Parse(signet.Groups["cost"].Value, System.Globalization.CultureInfo.InvariantCulture);
            if (amount > 0)
            {
                foreach (Match pip in Regex.Matches(signet.Groups["mana"].Value, @"\{([WUBRGC])\}", RegexOptions.IgnoreCase))
                {
                    colors |= GoldfishCostParser.Color(pip.Groups[1].Value.ToUpperInvariant());
                }

                permanentMana = new Mana(colors, amount);
            }
        }

        Mana sacrificeMana = permanent && SacrificeForMana.IsMatch(text)
            ? new Mana(ColorMask.White | ColorMask.Blue | ColorMask.Black | ColorMask.Red | ColorMask.Green, 1)
            : default;
        Mana ritualMana = ritual is null || permanent
            ? default : new Mana(Mask(ritual.ProducedColors), ritual.ProducedAmount);
        bool newCounterspell = spellIsInstant && !counterspell
            && frontLines.Any(line => SentenceBoundary.Split(line).Any(GoldfishAnswerWording.IsCounterspell));
        bool targeted = DeckStatClassifier.IsTargetedRemovalCard(fact.TypeLine, text);
        bool searchesXLands = GoldfishOracle.SearchesXLands(searchAbility, hasXCost);
        bool newTargeted = spellIsInstant && !targeted && !sweeper && effects.Count == 0
            && search is null && toBattlefield + toHand == 0 && !searchesXLands && ritualMana.Amount == 0
            && frontLines.Any(line => SentenceBoundary.Split(line).Any(GoldfishAnswerWording.IsRemoval));
        bool instantSpeed = spellIsInstant || HasWord(keywordLines, cardRules.StackAbilities.Flash);
        Answer answers = instantSpeed && (counterspell || newCounterspell) ? Answer.Counterspell : Answer.None;
        var response = cardRules.Counterspell(fact.Name, types, fact.FrontOracleText, out bool managedCounter, out string? counterNote);
        if (managedCounter)
        {
            answers = response is null ? Answer.None : Answer.Counterspell;
            newCounterspell = false;
        }
        if (spellIsInstant && InstantTargetProtection.IsMatch(text))
        {
            answers |= Answer.TargetedRemoval;
        }

        if (spellIsInstant && InstantDestroyProtection.IsMatch(text))
        {
            answers |= Answer.Destroy;
        }

        bool removalSpell = types.HasFlag(CardType.Instant) || types.HasFlag(CardType.Sorcery);
        var targetProfile = cardRules.TargetProfile(fact.Name, fact.FrontOracleText, types, out bool ownsRemoval, out string? removalNote);
        if (ownsRemoval)
        {
            targeted = targetProfile?.Removal is not null;
            newTargeted = false;
        }
        bool flying = (creature || spacecraft) && HasWord(keywordLines, cardRules.StackAbilities.Flying);
        bool otherEvasion = (creature || spacecraft) && (OtherEvasion.IsMatch(keywordLines) || Unblockable.IsMatch(text));
        int? trampleCharge = creature || spacecraft ? TrampleCharge(text, spacecraft) : null;
        ColorMask permanentColors = HasWord(keywordLines, "Devoid") ? ColorMask.None
            : castingCost.Symbols.Aggregate(ColorMask.None, (mask, symbol) => mask | symbol.Colors) & GoldfishMana.AnyColor;
        var profile = new GoldfishCard
        {
            Name = fact.Name,
            CastingRestrictions = cardRules.CastingRestrictions(fact.Name, fact.FrontOracleText, permanent),
            ManaValue = fact.ManaValue,
            PrintedManaCost = fact.ManaCost,
            CastingCost = castingCost,
            HasConvoke = HasWord(keywordLines, "Convoke"),
            CreatureColors = creature ? permanentColors : ColorMask.None,
            PermanentColors = permanentColors,
            IsLand = isLand,
            HasLandFace = hasLandFace,
            EntersUntapped = land?.EntersUntapped ?? false,
            IsBasicLand = isLand && HasWord(type, "Basic"),
            LandMana = land is null ? default : new Mana(Mask(land.Produces)
                | (land.ProducesColorless ? ColorMask.Colorless : ColorMask.None), land.ManaAmount),
            PermanentMana = permanentMana,
            RitualMana = ritualMana,
            LandsToBattlefield = toBattlefield,
            LandsToHand = toHand,
            SearchedLandsEnterTapped = tapped,
            SearchesBasicLandsOnly = basicsOnly,
            SearchesXLands = searchesXLands,
            SearchedLandTypes = searchedTypes,
            LandTypes = hasLandFace ? GoldfishOracle.LandTypes(fact.TypeLine.Split('—').Last()) : ColorMask.None,
            SacrificeMana = sacrificeMana,
            IsPermanent = permanent,
            Types = types,
            IsInstantSpeed = instantSpeed,
            IsTargetedRemoval = targeted || newTargeted,
            IsPlaneswalker = HasWord(type, "Planeswalker"),
            StartingLoyalty = HasWord(type, "Planeswalker")
                && int.TryParse(card.Loyalty ?? card.CardFaces?.FirstOrDefault()?.Loyalty, out int loyalty) && loyalty >= 0
                ? loyalty : null,
            TypedTarget = targetProfile,
            TableInteraction = ownsRemoval && targetProfile is null ? new(TableRemoval.Kind.Unsupported)
                : effects.Any(e => e.Kind is EffectKind.ReturnAttackers or EffectKind.ProtectUntilUntap)
                    ? default : TableRemoval.Profile(text, removalSpell, targeted || newTargeted, sweeper, fact.Name, hasXCost, cardRules, targetProfile),
            IsSweeper = sweeper,
            Answers = answers,
            HasBoardProtection = boardProtection,
            IsCreature = creature,
            IsLegendary = HasWord(type, "Legendary"),
            IsSaga = subtypes.Contains("Saga", StringComparer.OrdinalIgnoreCase),
            CyclingCost = cyclingCost,
            Subtypes = subtypes,
            CreatureSubtypes = creature ? subtypes : [],
            Power = powerFromLandNames ? 0 : creature ? fact.Power ?? (int)Math.Min(6, fact.ManaValue) : spacecraft ? fact.Power ?? 0 : 0,
            PowerFromLandNames = powerFromLandNames,
            Toughness = int.TryParse(card.Toughness ?? card.CardFaces?.FirstOrDefault()?.Toughness,
                System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int toughness)
                ? toughness : null,
            Station = spacecraft ? GoldfishStation.Profile(text, fact.Power) : null,
            StationMultiplier = GoldfishStation.Multiplier(text),
            UntapsFirstTap = permanent && FirstTapUntap.IsMatch(text),
            CounterMultiplier = counterMultiplier,
            WarpCost = warpCost,
            TapCounterBonus = permanent && ReadsTapCounterBonus(text, fact.Name) ? 1 : 0,
            FreeWithCommander = FreeWithCommander.IsMatch(text),
            SpacecraftEntryCharge = GoldfishStation.EntryCharge(text),
            IsEvasive = flying || otherEvasion || trampleCharge.HasValue,
            TrampleCharge = trampleCharge,
            HasFlying = flying,
            HasReach = (creature || spacecraft) && HasWord(keywordLines, "Reach"),
            HasOtherEvasion = otherEvasion,
            HasHaste = (creature || spacecraft) && HasWord(keywordLines, "Haste"),
            HasVigilance = (creature || spacecraft) && HasWord(keywordLines, "Vigilance"),
            HasTapAbility = TapAbility.IsMatch(text),
            Search = search,
            Effects = effects,
            PrintedAbilitiesBound = printedAbilitiesBound,
            ClauseLine = clauseLine,
            EffectLineIndexes = effectLineIndexes,
            EntryTriggerLines = permanent && effects.Count > 0
                ? abilities.Where(a => a.SourceEnters).Select(a => a.LineIndex).ToArray() : [],
            HasEntrySearchTrigger = permanent && searchLine >= 0
                && abilities.Any(a => a.LineIndex == searchLine && (a.SourceEnters || a.Timing == Trigger.EntersOrAttacks)),
        };
        if (managedCounter)
        {
            profile = profile with { OracleText = fact.FrontOracleText };
            profile = profile with { Counterspell = TableCounterspell.ReadProfile(profile, cardRules) };
        }
        var frontProfiledLines = new List<GoldfishOracleLine>(frontLines.Length);
        var withoutNewRemoval = newTargeted ? profile with { IsTargetedRemoval = false } : null;
        var linesWithoutNewRemoval = newTargeted ? new GoldfishOracleLine[frontLines.Length] : null;
        int minimumCharge = 0;
        for (int index = 0; index < frontLines.Length; index++)
        {
            string line = frontLines[index];
            GoldfishOracle.ReadTier(line, spacecraft, ref minimumCharge);
            var profiled = ProfileFrontLine(profile, index, newTargeted);
            // These policies select only the best top card or the two extra draws,
            // without enumerating every legal ordering or every card drawn this turn.
            if (printedAbilitiesBound && profiled.Status == GoldfishLineStatus.Read
                && effectLineIndexes.Contains(index) && effects.Any(effect => effect.Kind is EffectKind.ReorderLibrary or EffectKind.DrawThenPayOrTop))
            {
                if (printedAbilities.Any(ability => ability.Line == line
                    && ability.Effect.Kind is EffectKind.ReorderLibrary or EffectKind.DrawThenPayOrTop))
                {
                    profiled = profiled with { Status = GoldfishLineStatus.PartlyRead };
                }
            }
            frontProfiledLines.Add(profiled);
            if (withoutNewRemoval is not null && linesWithoutNewRemoval is not null)
            {
                linesWithoutNewRemoval[index] = ProfileFrontLine(withoutNewRemoval, index, false);
            }
        }

        IEnumerable<GoldfishOracleLine> lines = frontProfiledLines;
        if (fact.FaceOracleTexts.Count > 1)
        {
            lines = lines.Concat(fact.FaceOracleTexts.Skip(1).SelectMany((face, index) =>
            {
                bool landFace = index == 0 && !isLand && land is not null && fact.LandFaceOracleText is not null;
                return OracleLines(QuotedOrReminder.Replace(face, ""))
                    .Select(line => ReadLine(profile, fact.TypeLine, line, null, landFace, backFace: true));
            }));
        }

        string? simulationNote = counterNote ?? removalNote ?? GoldfishPlayer.ModelFor(fact.Name);
        if (text.Contains("Transmute", StringComparison.Ordinal)
            && ReadTransmute(frontProfiledLines, profile.ManaValue) is { } transmute)
        {
            int index = transmute.Index;
            MarkRead(index);
            profile = profile with { TransmuteCost = transmute.Cost, TransmuteLineIndex = index };
            string note = $"Transmutes for a card with mana value {profile.ManaValue}.";
            simulationNote = simulationNote is null ? note : $"{simulationNote} {note}";
        }

        if (permanent && !isLand && text.Contains(TappedEntryLine, StringComparison.Ordinal))
        {
            int index = frontProfiledLines.FindIndex(line => line.Text == TappedEntryLine
                && line.MinimumCharge == 0 && line.Status == GoldfishLineStatus.Unread);
            if (index >= 0)
            {
                MarkRead(index);
                profile = profile with { TapsOpposingCreatures = true };
                simulationNote = simulationNote is null ? TappedEntryLine : $"{simulationNote} {TappedEntryLine}";
            }
        }

        GoldfishCard? casalBackFace = GoldfishCasal.BackFace(card, profile);
        if (casalBackFace is not null)
        {
            lines = lines.Select(GoldfishCasal.ReadLine);
        }

        if (hasRalReturn)
        {
            lines = lines.Select(GoldfishRal.ReadLoyaltyLine);
        }

        profile = profile with
        {
            CasalBackFace = casalBackFace,
            RalBackFace = hasRalReturn ? GoldfishRal.BackFace(card, profile) : null,
            Lines = Array.AsReadOnly(lines.ToArray()),
            WithoutNewRemoval = linesWithoutNewRemoval is null ? null : (
                TableRemoval.Profile(text, removalSpell, targeted, sweeper, fact.Name, hasXCost, cardRules, targetProfile),
                Array.AsReadOnly(linesWithoutNewRemoval)),
            SimulationNote = simulationNote,
            IsModelled = profile.HasModelledRole || effects.Count > 0 || simulationNote is not null,
            OracleText = string.Join("\n", fact.FaceOracleTexts.Count > 1 ? fact.FaceOracleTexts : [fact.FrontOracleText]),
        };
        // Manabase estimates include colors a fetch can find. Only its own printed ability taps for mana.
        if (isLand && (cardRules.LandFetch(profile) is not null || GoldfishCardRules.Default.LandFetch(profile) is not null))
        {
            var direct = fact.ProducedMana.Aggregate(ColorMask.None, (mask, symbol) => mask | GoldfishCostParser.Color(symbol));
            if (direct == ColorMask.None && frontLines.Contains("{T}: Add {C}.", StringComparer.Ordinal))
            {
                direct = ColorMask.Colorless;
            }
            profile = profile with
            {
                LandMana = OwnTapMana.IsMatch(text) && direct != ColorMask.None ? new Mana(direct, fact.ManaAmount) : default,
            };
        }
        if (isLand && (cardRules.HasSagaDefinition(profile.Name) || GoldfishCardRules.Default.HasSagaDefinition(profile.Name)
            || (profile.IsSaga && fact.FrontOracleText.Contains("{T}: Add ", StringComparison.Ordinal))))
        {
            // ProducedMana includes quoted chapter grants, even before the chapter resolves.
            profile = profile with { LandMana = IndependentSagaMana(frontLines) };
        }
        profile = cardRules.BindCounterTransform(card, profile);
        profile = cardRules.Bind(profile, frontLines.Length, fact.FrontOracleText, fact.ManaCost, card);
        return profile with { Counterspell = TableCounterspell.ReadProfile(profile, cardRules) };

        // Both answer profiles must retain ownership after a saved reading selects the fallback.
        void MarkRead(int index)
        {
            frontProfiledLines[index] = frontProfiledLines[index] with { Status = GoldfishLineStatus.Read };
            if (linesWithoutNewRemoval is not null)
            {
                linesWithoutNewRemoval[index] = linesWithoutNewRemoval[index] with { Status = GoldfishLineStatus.Read };
            }
        }

        // Apply the front-face profile to the matching Oracle line and its recognized spans.
        GoldfishOracleLine ProfileFrontLine(GoldfishCard cardProfile, int index, bool newRemoval) =>
            ReadLine(grantsProtection && boardProtection && AttackGrant(frontLines[index])
                    ? cardProfile with { HasBoardProtection = false } : cardProfile,
                fact.TypeLine, frontLines[index], reads.GetValueOrDefault(index),
                land is not null && isLand, newAnswers: (newCounterspell, newRemoval))
                with
            { MinimumCharge = minimumCharge };
    }

    // Only claim one complete, unconditional ability. The general cost parser tolerates
    // unknown symbols, so admit only the printed forms this policy can actually pay.
    private static (int Index, Cost Cost)? ReadTransmute(IReadOnlyList<GoldfishOracleLine> lines, double manaValue)
    {
        if (manaValue is < 0 or > int.MaxValue || manaValue != Math.Truncate(manaValue))
        {
            return null;
        }

        const string prefix = "Transmute ";
        int index = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            GoldfishOracleLine line = lines[i];
            if (!line.Text.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            if (index >= 0 || line.MinimumCharge != 0 || line.Status != GoldfishLineStatus.Unread)
            {
                return null;
            }

            index = i;
        }

        if (index < 0)
        {
            return null;
        }

        string cost = lines[index].Text[prefix.Length..];
        return cost is "{1}{U}{U}" or "{1}{U}{B}" or "{1}{B}{B}"
            ? (index, GoldfishCostParser.Parse(cost))
            : null;
    }

    private static int RestoreTokenLine(GoldfishCardRules rules, string name, string oracle, string[] lines)
    {
        if (!oracle.Contains('"') || rules.TokenTemplate(name) is not { } token)
        {
            return -1;
        }

        string prefix = RuleLine(token.Line);
        int index = Array.FindIndex(lines, line => GoldfishReadingReader.NormalizeLine(line) == prefix);
        if (index < 0 || Array.FindIndex(lines, index + 1, line => GoldfishReadingReader.NormalizeLine(line) == prefix) >= 0
            || !OracleLines(oracle).Any(line => GoldfishReadingReader.NormalizeLine(line) == token.Line))
        {
            return -1;
        }

        lines[index] = token.Line;
        return index;
    }

    internal static string RuleLine(string text) =>
        GoldfishReadingReader.NormalizeLine(QuotedOrReminder.Replace(text, ""));

    /// <summary>Finds the minimum charge at which the permanent has trample.</summary>
    private static int? TrampleCharge(string text, bool spacecraft)
    {
        int? minimum = null;
        int charge = 0;
        foreach (string rawLine in text.Split('\n'))
        {
            string line = rawLine.Trim();
            if (spacecraft && GoldfishStation.TryTier(line, out int tier, out string ability))
            {
                charge = tier;
                line = ability;
            }

            if (line.TrimEnd('.').Split(',').Any(keyword => keyword.Trim().Equals("trample", StringComparison.OrdinalIgnoreCase)))
            {
                minimum = minimum is not int previous ? charge : Math.Min(previous, charge);
            }
        }

        return minimum;
    }

    /// <summary>Selects the first casting cost the mana model can pay.</summary>
    private static Cost? FirstPayableCost(string text, Regex pattern) =>
        text.Split('\n').Select(line => pattern.Match(line.Trim()))
            .Where(match => match.Success).Select(match => GoldfishCostParser.Parse(match.Groups["cost"].Value))
            .FirstOrDefault(cost => cost.IsPayable);

    /// <summary>Combines the source colors into a simulator mana mask.</summary>
    private static ColorMask Mask(IEnumerable<SourceColor> colors) =>
        colors.Aggregate(ColorMask.None, (mask, color) => mask | (color switch
        {
            SourceColor.White => ColorMask.White,
            SourceColor.Blue => ColorMask.Blue,
            SourceColor.Black => ColorMask.Black,
            SourceColor.Red => ColorMask.Red,
            SourceColor.Green => ColorMask.Green,
            SourceColor.Colorless => ColorMask.Colorless,
            _ => ColorMask.None,
        }));

    /// <summary>Tests for a rule word without treating a substring as a match.</summary>
    internal static bool HasWord(string text, string word) =>
        text.Split([' ', '\n', '\r', ',', '.', '—', ':', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Contains(word, StringComparer.OrdinalIgnoreCase);

    /// <summary>Checks whether the text supplies the supported bonus for counters placed when tapping a creature.</summary>
    private static bool ReadsTapCounterBonus(string text, string cardName)
    {
        foreach (Match match in TapCounterBonus.Matches(text))
        {
            string subject = match.Groups["subject"].Value;
            if (subject.Equals("this creature", StringComparison.OrdinalIgnoreCase)
                || subject.Equals(cardName, StringComparison.OrdinalIgnoreCase)
                || subject.Equals(GoldfishOracle.ShortName(cardName), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Creates a culture-invariant regular expression for matching Oracle text.</summary>
    internal static Regex Pattern(string pattern) =>
        new(pattern, RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(250));
}
