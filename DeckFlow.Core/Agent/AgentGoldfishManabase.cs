using System.Text.RegularExpressions;
using DeckFlow.Core.Analysis;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Agent;

/// <summary>Adapts the sealed card facts to the existing Manabase classifier.</summary>
internal static class AgentGoldfishManabase
{
    private const string ColorSymbols = @"(?:\{[WUBRGC]\}\s*)+";
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex ActivatedMana = new(
        @"^\s*(?<cost>[^:\r\n]*\{T\}[^:\r\n]*):\s*Add\s+(?:(?<colors>" + ColorSymbols +
        @")(?:or\s+(?<colors>" + ColorSymbols +
        @"))?|\w+\s+mana of any (?:one )?(?:color(?<identity> in your commander['’]s color identity)?|(?<anyType>type))" +
        @"(?: that (?:a land|lands) (?:you control|an opponent controls) could produce)?(?=\s*(?:[.,;\r\n]|$)))",
        Options | RegexOptions.Multiline);
    private static readonly Regex FixedMana = new(@"\bAdd\s+((?:\{[^}]+\}\s*)+)", Options);

    private static readonly (string Type, string Symbol)[] BasicTypes =
        [("Plains", "W"), ("Island", "U"), ("Swamp", "B"), ("Mountain", "R"), ("Forest", "G")];

    /// <summary>Classifies the card’s land and mana roles from its printed facts.</summary>
    internal static ManabaseDeck Classify(IReadOnlyList<AgentGoldfishDeckCard> deck, HashSet<Guid> commanders)
    {
        string[] identity = deck.Where(card => commanders.Contains(card.CardId))
            .SelectMany(card => card.Facts?.ColorIdentity ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        CardFact[] cards = deck.Where(card => card.Facts is not null)
            .Select(card => ToCardFact(card, commanders.Contains(card.CardId), identity)).ToArray();
        return ManabaseClassifier.Classify(cards, payLifeUntapped: true, checkLandUntapped: true);
    }

    /// <summary>Applies the manabase interpretation to the simulation card.</summary>
    internal static AgentGoldfishParseResult Apply(
        AgentGoldfishDeckCard card, ManaSource? source, OneShotMana? oneShot, bool isCreature)
    {
        AgentGoldfishParseResult parsed = card.ParseResult;
        if (source is { Produces.Count: > 0 })
        {
            AgentGoldfishProducerKind kind = source.IsLand ? AgentGoldfishProducerKind.Land
                : isCreature ? AgentGoldfishProducerKind.Dork : AgentGoldfishProducerKind.Rock;
            IReadOnlyList<ManaColor>[] options = source.Produces.Select(color => (IReadOnlyList<ManaColor>)[color])
                .ToArray();
            return WithManaEffect(parsed, new AgentGoldfishManaProducer(kind, Math.Max(1, source.ManaAmount),
                Array.AsReadOnly(options)), FrontText(card.Facts!));
        }

        if (oneShot is not null)
        {
            string text = FrontText(card.Facts!);
            if (AgentGoldfishEffectParser.HasRequiredAdditionalCost(text))
            {
                return parsed;
            }

            ParsedManaCost output = ManaCostParser.Parse(FixedMana.Match(text).Groups[1].Value);
            ManaColor[] colors = oneShot.ProducedColors
                .SelectMany(color => Enumerable.Repeat(color, output.Pips.GetValueOrDefault(color))).ToArray();
            return WithManaEffect(parsed, new AgentGoldfishRitual(oneShot.NetMana, Array.AsReadOnly(colors)),
                text);
        }

        return parsed;
    }

    /// <summary>Attaches the recognized mana production effect to the card.</summary>
    private static AgentGoldfishParseResult WithManaEffect(
        AgentGoldfishParseResult parsed, AgentGoldfishEffect mana, string text)
    {
        AgentGoldfishEffect[] effects = [mana, .. parsed.Effects.Where(effect => effect.GetType() != mana.GetType())];
        Match activation = ActivatedMana.Match(text);
        bool standaloneMana = activation.Success && activation.Index == 0
            && text[activation.Length..].Trim().TrimEnd('.').Length == 0
            && string.Equals(activation.Groups["cost"].Value.Trim(), "{T}", StringComparison.OrdinalIgnoreCase);
        var status = parsed.Status == AgentGoldfishModelingStatus.FullyModeled || standaloneMana
            ? AgentGoldfishModelingStatus.FullyModeled : AgentGoldfishModelingStatus.PartiallyModeled;
        return new AgentGoldfishParseResult(parsed.CardId, status, Array.AsReadOnly(effects));
    }

    /// <summary>Converts the simulated card to the facts consumed by the manabase classifier.</summary>
    private static CardFact ToCardFact(AgentGoldfishDeckCard card, bool isCommander, string[] identity)
    {
        AgentCardFacts facts = card.Facts!;
        AgentCardFaceFacts? front = facts.Faces?.FirstOrDefault();
        string typeLine = (front is null ? facts.TypeLine : front.TypeLine) ?? "";
        string? manaCost = front is null ? facts.ManaCost : front.ManaCost;
        string text = FrontText(facts);
        string[] types = typeLine.Split(['—', '–', ' '], StringSplitOptions.RemoveEmptyEntries);
        bool isLand = types.Contains("Land", StringComparer.OrdinalIgnoreCase);
        return new CardFact
        {
            // Source names are the classifier's join key. Preserve canonical identity across its results.
            Name = card.CardId.ToString("D"),
            Quantity = card.Quantity,
            ManaCost = manaCost,
            ManaValue = ManaCostParser.Parse(manaCost).ManaValue,
            TypeLine = typeLine,
            OracleText = text,
            IsCommander = isCommander,
            HasLandFace = isLand,
            LandFaceOracleText = isLand ? text : null,
            ManaAmount = ManaProductionAmount.Parse(text),
            ProducedMana = ProducedMana(text, types, isLand, identity)
        };
    }

    // Agent facts do not carry Scryfall's produced_mana. Recover the explicit output of tap
    // abilities and the intrinsic mana of typed lands. The classifier resolves fetches and timing.
    /// <summary>Determines which mana the source can supply.</summary>
    internal static string[] ProducedMana(string text, string[] types, bool isLand, string[] identity)
    {
        IEnumerable<string> symbols = isLand
            ? BasicTypes.Where(entry => types.Contains(entry.Type, StringComparer.OrdinalIgnoreCase))
                .Select(entry => entry.Symbol)
            : [];
        foreach (Match activation in ActivatedMana.Matches(text))
        {
            if (activation.Groups["colors"].Success)
            {
                symbols = symbols.Concat(activation.Groups["colors"].Captures.SelectMany(capture =>
                    ManaCostParser.Parse(capture.Value).Pips.Keys.Select(Symbol)));
            }
            else
            {
                IEnumerable<string> colors = activation.Groups["identity"].Success
                    ? identity : BasicTypes.Select(entry => entry.Symbol);
                symbols = symbols.Concat(activation.Groups["anyType"].Success ? colors.Append("C") : colors);
            }
        }

        return symbols.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>Maps a mana color to its symbol.</summary>
    private static string Symbol(ManaColor color) => color == ManaColor.Blue ? "U" : color.ToString()[..1];

    /// <summary>Selects the front face’s rules text for mana classification.</summary>
    private static string FrontText(AgentCardFacts facts)
    {
        AgentCardFaceFacts? front = facts.Faces?.FirstOrDefault();
        return OracleText.StripReminderText((front is null ? facts.OracleText : front.OracleText) ?? "").Trim();
    }
}
