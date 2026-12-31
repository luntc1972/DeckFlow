using System.Globalization;
using System.Text.RegularExpressions;
using static DeckFlow.Core.Goldfish.GoldfishCard;
using static DeckFlow.Core.Goldfish.GoldfishCardProfiler;

namespace DeckFlow.Core.Goldfish;

/// <summary>Reads supported effects, costs, and event timing from normalized Oracle text.</summary>
internal static class GoldfishOracle
{
    private const string Number = @"(?:[0-9]{1,3}|a|an|one|two|three|four|five|six|seven|eight|nine|ten|X)";
    private const string ToBattlefield = @"onto the battlefield(?<tapped> tapped)?";

    private static readonly Regex LibrarySearch = Pattern(
        @"^\s*(?:you may )?search your library(?: and/or graveyard)? for (?<query>[^\n]{1,120}?(?:\bcards?| or less|\bcard named [^\n]{1,100}?(?=,\s*(?:reveal|put)\b))),[^.\n]{0,40}?\bput\s+(?<put>[^.\n]{1,160})");
    private static readonly Regex RampQuery = Pattern(
        $@"^(?:up to )?(?<count>{Number}) (?:(?<basic>basic )?land|(?<types>(?:Plains|Island|Swamp|Mountain|Forest)(?:(?:, (?:or )?| or )(?:Plains|Island|Swamp|Mountain|Forest))*)) cards?$");
    private static readonly Regex RampBattlefield = Pattern(
        $@"^(?:it|them|that card|(?<count>{Number}) of them|(?<count>{Number})) {ToBattlefield}(?<hand> and (?:the other|the rest) into your hand)?(?:,? then shuffle)?$");
    private static readonly Regex TutorQuery = Pattern(
        @"^an? (?:(?<type>(?:creature|artifact|enchantment|instant|sorcery|land|aura|equipment|spacecraft)(?:(?:,? or |, )(?:creature|artifact|enchantment|instant|sorcery|land|aura|equipment|spacecraft)){0,7}) )?card(?: with mana value (?<maximum>[0-9]{1,3}|X) or less)?$");
    private static readonly Regex NamedOrBasic = Pattern(
        @"^(?:(?<basic>a basic land card)(?: or )?)?(?:a card named (?<name>[^\n]{1,100}))?$");
    private static readonly Regex RevealTop = Pattern(
        @"^reveal the top card of your library\. You may cast that card without paying its mana cost if that spell's mana value is equal to or less than the number of differently named lands you control\. If it's a land card, you may put it onto the battlefield tapped\. If that card is still on top of your library, draw a card\.$");

    private const string GhostCounsel = "Niv-Mizzet, Ghost Counsel";
    private const string GhostCounselDrain = "{T}: Each opponent loses 1 life and you gain 1 life.";
    private const string GhostCounselDraw = "you may pay that much life. If you do, draw that many cards.";

    private static readonly Regex Activation = Pattern(
        @"^(?:strange new worlds — )?(?<cost>(?:\{[0-9WUBRGC/]+\})+)(?<tap>, \{T\})?:\s*(?<effect>.+)$");
    internal const string ArtifactBlueManaLine = "Tap an untapped artifact you control: Add {U}.";
    private const string TithePaymentLine = "that player may pay {2}. If the player doesn't, you create a Treasure token.";

    private static readonly Regex LegendaryCreatureMana = Pattern(
        @"^tap an untapped legendary creature you control: add one mana of any color\.?$");
    internal static readonly Regex Warp = Pattern(@"^warp (?<cost>(?:\{[0-9WUBRGC/]+\})+)\.?$");
    internal static readonly Regex Cycling = Pattern(@"^cycling (?<cost>(?:\{[0-9WUBRGC/]+\})+)\.?$");
    internal static readonly Regex Kicker = Pattern(@"^(?:multi)?kicker (?:\{[0-9WUBRGC/]+\})+\.?$");
    internal static readonly Regex KickedRider = Pattern(@"^if (?:this spell|it) was kicked, .+$");
    private static readonly Regex TapCreatures = Pattern(
        $@"^tap (?<count>{Number}) untapped (?<subtype>[a-z]+)s you control: search your library for a spacecraft card, put it onto the battlefield with (?<charge>{Number}) charge counters on it, then shuffle\.?$");
    private static readonly Regex ArtifactSearch = Pattern(
        @"^\{T\}: target artifact creature['’]s controller sacrifices it\. that player may search their library for a noncreature artifact card, put it onto the battlefield, then shuffle\.?$");
    private static readonly Regex DeployFromHand = Pattern(
        @"^(?:strange new worlds — )?you may put a creature or spacecraft card from your hand onto the battlefield\. it enters with x additional \+1/\+1 counters on it if it's a creature and x additional charge counters on it if it's a spacecraft, where x is the number of differently named lands you control\.?$");
    private static readonly Regex TypedToken = Pattern(
        @"^\d+/\d+ (?:(?:white|blue|black|red|green|colorless) )?(?<types>[a-z]+(?: [a-z]+)*) creature tokens?$");
    private static readonly Regex RevealLands = Pattern(
        $@"^reveal cards from the top of your library until you reveal (?<count>{Number}) land cards?\. put (?:those land cards|that card) onto the battlefield(?<tapped> tapped)? and (?:put )?the rest on the bottom of your library in a random order\.?$");
    private static readonly Regex ExilePermanents = Pattern(
        $@"^exile the top (?<count>{Number}) cards? of your library\. put all permanent cards exiled this way onto the battlefield\.?$");
    private static readonly Regex PlayExiledTop = Pattern(
        @"^exile the top card of your library\. you may play that card this turn\.?$");
    private static readonly Regex FirstCharge = Pattern(
        @"^one or more charge counters are put on (?<subject>.+) for the first time each turn$");
    private static readonly Regex CommanderCounter = Pattern(
        @"^put a \+1/\+1 counter on it,? then ");
    private static readonly Regex RevealLandOrDraw = Pattern(
        @"^scry [0-9]+(?:\. |, then )(?<reveal>reveal the top card of your library\. If it's a land card, put it onto the battlefield tapped\. Otherwise, draw a card\.?)$");
    private static readonly Regex LifeGain = Pattern($@"^(?:you )?gain (?<count>{Number}) life\b");
    private static readonly Regex DrawLifeLoss = Pattern($@"^ and you lose (?<count>{Number}) life\b");
    private static readonly Regex LifeLoss = Pattern($@"^you lose (?<count>{Number}) life\b");
    private static readonly Regex TargetDrain = Pattern($@"^target opponent loses (?<count>{Number}) life\b");
    private static readonly Regex DrainGain = Pattern($@"^ and (?:you )?gain (?:(?<count>{Number}) life|(?<lost>life equal to the life lost this way))\b");
    private static readonly Regex GainLifeLost = Pattern(@"^(?:you )?gain life equal to the life lost this way$");
    private static readonly Regex Discover = Pattern($@"^discover (?<count>{Number})\b");
    private static readonly Regex AdditionalLand = Pattern(@"^you may play an additional land on each of your turns$");
    internal static readonly Regex LandNamePower = Pattern(
        @"^.+(?:'|’)s (?:power is|power and toughness are each) equal to the number of differently named lands you control\.?$");

    private static readonly Regex TutorDestination = Pattern(
        $@"^(?:it|that card|the card) (?<where>into your hand|on top(?: of your library)?|{ToBattlefield})(?:,? then shuffle)?$");
    private static readonly Regex TargetCharge = Pattern(
        $@"^put (?<count>{Number}) charge counters? on target (?:spacecraft|artifact)$");
    private static readonly Regex HistoricFromTop = Pattern(
        @"^(?:would you like a\.\.\.\? — )?once each turn, you may play a historic land or cast a historic spell from the top of your library\. When you do, create a Food token\.?$");
    private static readonly Regex HistoricInvestigation = Pattern(
        @"^whenever you cast a historic spell, investigate\. This ability triggers only once each turn\.?$");
    private static readonly Regex ForeshadowCounter = Pattern(
        @"^put a foreshadow counter on (?:this enchantment|Ominous Seas)\.?$");
    private static readonly Regex ForeshadowActivation = Pattern(
        @"^remove eight foreshadow counters from (?:this enchantment|Ominous Seas): create an 8/8 blue Kraken creature token\.?$");
    private static readonly Regex SourceCounter = Pattern($@"^put (?<count>{Number}) \+1/\+1 counters? on (?<target>.+)$");
    private static readonly Regex LandsFromHand = Pattern(
        $@"^(?:you may )?put (?:up to )?(?<count>{Number}) land cards? from your hand onto the battlefield(?<tapped> tapped)?$");
    private static readonly Regex LandsFromTop = Pattern(@"^you may play lands from the top of your library$");
    private static readonly Regex SorceryRider = Pattern(@"\. Activate only as a sorcery$");
    private static readonly Regex Draw = Pattern($@"^(?:you may |you )?draw (?<count>{Number}) cards?\b");
    /// <summary>Detects a conditional clause left in an end-step action.</summary>
    private static readonly Regex EndStepIf = Pattern(@"\bif\b");
    private static readonly Regex DrawLifeGained = Pattern(@"^ if you've gained (?<count>[0-9]{1,3}) or more life this turn$");
    private static readonly Regex Treasure = Pattern($@"^(?:you may )?create (?<count>{Number}) Treasure tokens?\b");
    private static readonly Regex Tokens = Pattern(
        $@"^(?:you may )?create (?<count>{Number}) (?<power>[0-9]{{1,3}})/(?<toughness>[0-9]{{1,3}}) [^.\n]{{0,90}}\bcreature tokens?\b");
    private static readonly Regex Drain = Pattern(
        $@"(?:^each opponent loses (?<count>{Number}) life\b|\bdeals? (?<count>{Number}) damage to each opponent\b)");
    private static readonly Regex Pump = Pattern(
        @"^(?<other>other )?(?:[a-z ,]{1,80}(?:, | and | or ))?(?<ship>spacecraft creatures)(?:(?:, | and | or )[a-z ,]{1,80})? you control get \+(?<power>[0-9]{1,3}|X)/(?<toughness>[+-]?[0-9X]{1,3})(?<temporary> until end of turn)?");

    private static readonly Regex TeamPump = Pattern(
        @"^(?<other>other )?creatures you control get \+(?<power>[0-9]{1,3}|X)/(?<toughness>[+-]?[0-9X]{1,3})(?<temporary> until end of turn)?");
    private static readonly Regex DamageDraw = Pattern(@"^(?:you may )?draw that many cards\b");

    internal static readonly Regex ActionBoundary = Pattern(
        @"\.\s*|,?\s+(?:then|and)\s+(?=(?:draw|create|put|reveal|you draw|you may put|investigate|proliferate)\b)");
    private static readonly Regex CounterPump = Pattern(
        $@"^put (?<count>{Number}) \+1/\+1 counters? on each creature you control\b");

    private static readonly Regex TriggerPrefix = Pattern(
        @"^(?:[^—:\n]{1,70}\s*—\s*)?(?<prefix>when(?:ever)? |at )(?<condition>[^\n]{1,160}?),\s*(?<effect>[^\n]{1,1000})$");
    private static readonly Regex Entry = Pattern(
        @"^(?:this [a-z ]{1,24}|[^,]{1,80}) enters(?: the battlefield)?$");
    private static readonly Regex Attack = Pattern(
        @"^(?:this [a-z ]{1,24}|[^,]{1,80}) attacks$");
    private static readonly Regex TriggeredOrActivated = Pattern(
        @"^(?:when\b|whenever\b|at\b|landfall\b)|^[^:.]{1,100}:");

    /// <summary>Reads the count, destination, and restrictions of a land search.</summary>
    internal static (int Battlefield, int Hand, bool Tapped, bool BasicsOnly, ManaColor Types) LandRamp(Match search)
    {
        Match query = RampQuery.Match(search.Groups["query"].Value);
        Match place = RampBattlefield.Match(search.Groups["put"].Value);
        if (!query.Success || !place.Success)
        {
            return default;
        }

        int total = Count(query.Groups["count"].Value);
        int battlefield = place.Groups["count"].Success ? Count(place.Groups["count"].Value) : total;
        return (battlefield, place.Groups["hand"].Success ? total - battlefield : 0,
            place.Groups["tapped"].Success, query.Groups["basic"].Success, LandTypes(query.Groups["types"].Value));
    }

    /// <summary>Reads the allowed basic land names in a search expression.</summary>
    internal static ManaColor LandTypes(string text)
    {
        ManaColor types = ManaColor.None;
        foreach (string word in text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            types |= word.ToLowerInvariant() switch
            {
                "plains" => ManaColor.White,
                "island" => ManaColor.Blue,
                "swamp" => ManaColor.Black,
                "mountain" => ManaColor.Red,
                "forest" => ManaColor.Green,
                _ => ManaColor.None,
            };
        }

        return types;
    }

    /// <summary>Identifies a search whose land count depends on the paid X.</summary>
    internal static bool SearchesXLands(Match search, bool hasXCost) =>
        hasXCost && IsX(RampQuery.Match(search.Groups["query"].Value), "count");

    /// <summary>Builds the supported tutor profile from a matching library search.</summary>
    internal static Tutor? Search(Match search, Trigger timing, int charge)
    {
        Match query = TutorQuery.Match(search.Groups["query"].Value);
        Match special = NamedOrBasic.Match(search.Groups["query"].Value);
        Match place = TutorDestination.Match(search.Groups["put"].Value);
        bool basic = special.Groups["basic"].Success;
        string? name = special.Groups["name"].Success ? special.Groups["name"].Value : null;
        if ((!query.Success && !basic && name is null) || !place.Success)
        {
            return null;
        }

        string destination = place.Groups["where"].Value.ToLowerInvariant();
        string cap = query.Groups["maximum"].Value;
        int? maximum = cap.Length == 0 ? null : cap.Equals("X", StringComparison.OrdinalIgnoreCase) ? 0 : Count(cap);
        return new Tutor(Types(query.Groups["type"].Value), maximum, destination switch
        {
            "into your hand" => Destination.Hand,
            "on top" or "on top of your library" => Destination.LibraryTop,
            _ => Destination.Battlefield,
        }, place.Groups["tapped"].Success)
        {
            BasicLand = basic,
            CardName = name,
            Trigger = timing,
            MinimumCharge = charge,
        };
    }

    /// <summary>Finds the first supported search among the card's parsed abilities.</summary>
    internal static (Match Match, Trigger Timing, int Charge, int LineIndex) FindSearch(
        IEnumerable<(Trigger Timing, string Text, int Charge, int LineIndex, bool SourceEnters, bool WatchesEveryPlayer)> abilities)
    {
        foreach (var (timing, text, charge, lineIndex, _, _) in abilities)
        {
            if (timing is Trigger.Resolution or Trigger.EntersOrAttacks)
            {
                Match search = LibrarySearch.Match(text);
                if (search.Success)
                {
                    return (search, timing, charge, lineIndex);
                }
            }
        }

        return (Match.Empty, Trigger.Resolution, 0, -1);
    }

    /// <summary>Matches the printed optional discard-and-draw clause.</summary>
    private static readonly Regex HandExchange = Pattern(
        $@"(?:^|\n)[ \t]*•?[ \t]*each player may discard their hand and draw (?<count>{Number}) cards?\.");

    /// <summary>Reads the replacement hand size from an optional hand exchange clause.</summary>
    internal static int HandExchangeDrawCount(string text)
    {
        if (!text.Contains("may discard their hand and draw ", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        Match match = HandExchange.Match(text);
        return match.Success ? Count(match.Groups["count"].Value) : 0;
    }

    /// <summary>Translates ability text supplied without a table-wide trigger.</summary>
    internal static IReadOnlyList<Effect> Effects(
        IEnumerable<(Trigger Timing, string Text, int Charge, int LineIndex, bool SourceEnters)> abilities,
        string cardName, bool hasXCost, out IReadOnlyList<int> lineIndexes,
        out Dictionary<int, List<(int Start, int End)>> reads) =>
        Effects(abilities.Select(ability => (ability.Timing, ability.Text, ability.Charge, ability.LineIndex,
            ability.SourceEnters, false)), cardName, hasXCost, out lineIndexes, out reads);

    /// <summary>Translates parsed abilities into effects and records their source spans.</summary>
    internal static IReadOnlyList<Effect> Effects(
        IEnumerable<(Trigger Timing, string Text, int Charge, int LineIndex, bool SourceEnters, bool WatchesEveryPlayer)> abilities,
        string cardName, bool hasXCost, out IReadOnlyList<int> lineIndexes,
        out Dictionary<int, List<(int Start, int End)>> reads)
    {
        var effects = new List<Effect>();
        var indexes = new List<int>();
        reads = new();
        foreach (var (timing, abilityText, charge, lineIndex, sourceEnters, watchesEveryPlayer) in abilities)
        {
            string text = abilityText;
            int conditionLength = 0;
            EndStepRule endStepRule = EndStepRule.None;
            if (timing == Trigger.EndStep && text.StartsWith("if ", StringComparison.OrdinalIgnoreCase))
            {
                int comma = text.IndexOf(',');
                if (comma < 0 || (endStepRule = ReadEndStepCondition(text[..comma])) == EndStepRule.None)
                {
                    continue;
                }

                text = text[(comma + 1)..].TrimStart();
                conditionLength = abilityText.Length - text.Length;
            }

            if (timing == Trigger.EndStep && EndStepIf.IsMatch(text))
            {
                // Blank entire sentences so the remaining actions keep their original source offsets.
                text = string.Join('.', text.Split('.').Select(sentence =>
                    ActionBoundary.Split(sentence).Any(HasUnknownEndStepCondition)
                        ? new string(' ', sentence.Length)
                        : sentence));
            }

            if (HandExchangeDrawCount(text) > 0)
            {
                // The exchange model resolves the discard and draw together.
                continue;
            }

            if (cardName == "Black Market Connections")
            {
                // Resolve the selected modes together at the first main phase, including their life costs.
                continue;
            }

            if (cardName == "Enduring Tenacity" && timing == Trigger.LifeGained
                && text == "target opponent loses that much life.")
            {
                effects.Add(new Effect(EffectKind.TargetOpponentLifeLoss, timing, 0) { AmountFromLifeEvent = true });
                indexes.Add(lineIndex);
                reads.Add(lineIndex, [(0, text.Length)]);
                continue;
            }

            if (cardName == "Starving Revenant")
            {
                Effect? revenant = (timing, text) switch
                {
                    (Trigger.CardDrawn, "if there are eight or more permanent cards in your graveyard, target opponent loses 1 life and you gain 1 life.")
                        => new Effect(EffectKind.TargetOpponentLifeLoss, timing, 1) { DrainLifeGain = 1, RequiresDescendEight = true },
                    (Trigger.Resolution, "surveil 2. Then for each card you put on top of your library, you draw a card and you lose 3 life.")
                        => new Effect(EffectKind.RevenantSurveil, timing, 2),
                    _ => null,
                };
                if (revenant is not null)
                {
                    effects.Add(revenant);
                    indexes.Add(lineIndex);
                    reads.Add(lineIndex, [(0, text.Length)]);
                    continue;
                }
            }

            if (cardName == GhostCounsel)
            {
                Effect? counsel = (timing, text) switch
                {
                    (Trigger.LifeGained, GhostCounselDraw) => new Effect(EffectKind.DrawWithGainedLife, timing, 0) { AmountFromLifeEvent = true },
                    (Trigger.Activation, GhostCounselDrain) => new Effect(EffectKind.OpponentLifeLoss, timing, 1)
                    {
                        DrainLifeGain = 1,
                        ActivationTaps = true,
                        ActivationCost = new Cost(),
                    },
                    _ => null,
                };
                if (counsel is not null)
                {
                    effects.Add(counsel);
                    indexes.Add(lineIndex);
                    reads.Add(lineIndex, [(0, text.Length)]);
                    continue;
                }
            }

            if (timing == Trigger.Continuous && DiscardManaEffect(cardName, text) is { } discardMana)
            {
                effects.Add(new Effect(discardMana, timing, 1));
                indexes.Add(lineIndex);
                reads.Add(lineIndex, [(0, text.Length)]);
                continue;
            }

            if (timing == Trigger.Continuous && IsInstantOrSorceryDiscount(text))
            {
                effects.Add(new Effect(EffectKind.SpellsCostLess, timing, 1) { SpellFilter = GoldfishSpellFilter.InstantOrSorcery });
                indexes.Add(lineIndex);
                reads.Add(lineIndex, [(0, text.Length)]);
                continue;
            }

            if (timing == Trigger.Continuous && HistoricFromTop.IsMatch(text))
            {
                effects.Add(new Effect(EffectKind.HistoricFromTop, timing, 1) { MinimumCharge = charge });
                indexes.Add(lineIndex);
                reads.Add(lineIndex, [(0, text.Length)]);
                continue;
            }

            if (timing == Trigger.AnyTokenMade && cardName.Equals("Belladonna Took", StringComparison.OrdinalIgnoreCase)
                && text.Equals("you gain 1 life if this is the first time this ability has resolved this turn. "
                    + "If it's the second time, draw a card. If it's the third time, put a +1/+1 counter on each creature you control.",
                    StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(new Effect(EffectKind.BelladonnaTokenEntry, timing, 1));
                indexes.Add(lineIndex);
                reads.Add(lineIndex, [(0, text.Length)]);
                continue;
            }

            if (timing == Trigger.TokenBatchEntered && text.Equals("you may draw a card.", StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(new Effect(EffectKind.Draw, timing, 1) { MinimumCharge = charge, OptionalDraw = true });
                indexes.Add(lineIndex);
                reads.Add(lineIndex, [(0, text.Length)]);
                continue;
            }

            if (timing == Trigger.OpponentDrawsCard && text.Equals(TithePaymentLine, StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(new Effect(EffectKind.OpponentDrawTax, timing, 2) { MinimumCharge = charge });
                indexes.Add(lineIndex);
                continue;
            }

            bool grantFlying = text.Equals("Other artifact creatures you control have flying.", StringComparison.OrdinalIgnoreCase);
            bool animateArtifacts = text.Equals(
                "Each noncreature artifact you control becomes a 4/4 artifact creature until end of turn.", StringComparison.OrdinalIgnoreCase);
            if (timing == Trigger.Resolution && (grantFlying || animateArtifacts))
            {
                var artifactCombat = grantFlying
                    ? new Effect(EffectKind.GrantArtifactFlying, Trigger.Continuous, 0)
                    : new Effect(EffectKind.AnimateArtifacts, Trigger.Resolution, 4);
                effects.Add(artifactCombat with { MinimumCharge = charge });
                indexes.Add(lineIndex);
                reads.Add(lineIndex, [(0, text.Length)]);
                continue;
            }

            if (timing == Trigger.HistoricCastOnceEachTurn)
            {
                effects.Add(new Effect(EffectKind.Investigate, timing, 1) { MinimumCharge = charge });
                indexes.Add(lineIndex);
                reads.Add(lineIndex, [(0, text.Length)]);
                continue;
            }

            if (timing == Trigger.Activation)
            {
                if (IsForeshadowActivation(cardName, text))
                {
                    effects.Add(new Effect(EffectKind.Tokens, timing, 1, TokenPower: 8)
                    {
                        Toughness = 8,
                        TokenSubtypes = "Kraken",
                        TokenColors = ManaColor.Blue,
                        ActivationCost = new Cost(),
                        ActivationForeshadowCost = 8,
                    });
                    indexes.Add(lineIndex);
                    reads.Add(lineIndex, [(0, text.Length)]);
                    continue;
                }

                Match tapCreatures = TapCreatures.Match(text);
                if (tapCreatures.Success)
                {
                    effects.Add(new Effect(EffectKind.ChargedSpacecraftSearch, timing, Count(tapCreatures.Groups["charge"].Value))
                    {
                        MinimumCharge = charge,
                        ActivationSubtype = tapCreatures.Groups["subtype"].Value,
                        ActivationCreatures = Count(tapCreatures.Groups["count"].Value),
                    });
                    indexes.Add(lineIndex);
                    reads.Add(lineIndex, [(0, text.Length)]);
                    continue;
                }

                if (text.Equals(ArtifactBlueManaLine, StringComparison.OrdinalIgnoreCase))
                {
                    effects.Add(new Effect(EffectKind.ArtifactBlueMana, Trigger.Continuous, 1) { MinimumCharge = charge });
                    indexes.Add(lineIndex);
                    continue;
                }

                if (LegendaryCreatureMana.IsMatch(text))
                {
                    effects.Add(new Effect(EffectKind.LegendaryCreatureMana, Trigger.Continuous, 1) { MinimumCharge = charge });
                    indexes.Add(lineIndex);
                    reads.Add(lineIndex, [(0, text.Length)]);
                    continue;
                }

                if (ArtifactSearch.IsMatch(text))
                {
                    effects.Add(new Effect(EffectKind.ArtifactSearch, timing, 0)
                    {
                        MinimumCharge = charge,
                        ActivationCost = new Cost(),
                        ActivationTaps = true,
                    });
                    indexes.Add(lineIndex);
                    reads.Add(lineIndex, [(0, text.Length)]);
                    continue;
                }

                Match activation = Activation.Match(text);
                Cost cost = GoldfishCostParser.Parse(activation.Groups["cost"].Value);
                if (!cost.IsPayable)
                {
                    continue;
                }

                Group instruction = activation.Groups["effect"];
                Match reveal = RevealLandOrDraw.Match(instruction.Value);
                var selected = new List<Effect>(1);
                string action = instruction.Value.TrimEnd('.');
                Match sorcery = SorceryRider.Match(action);
                if (sorcery.Success)
                {
                    action = action[..sorcery.Index];
                }
                bool deploy = DeployFromHand.IsMatch(action);
                int length = reveal.Success || deploy
                    ? action.Length
                    : AddEffect(selected, timing, action, cardName, hasXCost: false);
                if (reveal.Success)
                {
                    selected.Add(new Effect(EffectKind.RevealLandOrDraw, timing, 0));
                }

                if (deploy)
                {
                    selected.Add(new Effect(EffectKind.DeployFromHand, timing, 0));
                }

                if (selected.Count == 1 && selected[0].Kind == EffectKind.Draw && length < action.Length)
                {
                    Match separator = ActionBoundary.Match(action, length);
                    if (separator.Success && separator.Index == length
                        && LandPlacement(action[(separator.Index + separator.Length)..], timing) is { } placement)
                    {
                        selected[0] = selected[0] with { LandFollowup = placement };
                        length = action.Length;
                    }
                }

                if (selected.Count == 1 && selected[0].Trigger == timing && length == action.Length)
                {
                    effects.Add(selected[0] with
                    {
                        MinimumCharge = charge,
                        ActivationCost = cost,
                        ActivationTaps = activation.Groups["tap"].Success,
                    });
                    indexes.Add(lineIndex);
                    reads.Add(lineIndex, [(0, instruction.Index + length + sorcery.Length)]);
                }

                continue;
            }

            if (timing == Trigger.Resolution && AddCombatKeywords(effects, indexes, text, charge, lineIndex))
            {
                continue;
            }

            if (timing == Trigger.EntersOrAttacks && RevealTop.IsMatch(text))
            {
                effects.Add(new Effect(EffectKind.RevealTop, timing, 0) { MinimumCharge = charge });
                indexes.Add(lineIndex);
                reads.Add(lineIndex, [(0, text.Length)]);
                continue;
            }

            Match commander = timing == Trigger.CommanderEntersOrAttacks ? CommanderCounter.Match(text) : Match.Empty;
            Match lands = RevealLands.Match(text[commander.Length..]);
            Match exiled = ExilePermanents.Match(text);
            if (lands.Success || exiled.Success || PlayExiledTop.IsMatch(text))
            {
                if (commander.Success)
                {
                    effects.Add(new Effect(EffectKind.CommanderCounter, timing, 1) { MinimumCharge = charge });
                    indexes.Add(lineIndex);
                }

                EffectKind kind = lands.Success ? EffectKind.RevealLands
                    : exiled.Success ? EffectKind.ExilePermanents : EffectKind.PlayExiledTop;
                effects.Add(new Effect(kind, timing, lands.Success ? Count(lands.Groups["count"].Value) : exiled.Success ? Count(exiled.Groups["count"].Value) : 0)
                {
                    MinimumCharge = charge,
                    LandsEnterTapped = lands.Groups["tapped"].Success,
                });
                indexes.Add(lineIndex);
                reads.Add(lineIndex, [(0, text.Length)]);
                continue;
            }

            int first = effects.Count;
            int offset = 0;
            var spans = new List<(int Start, int End)>();
            foreach (string instruction in ActionBoundary.Split(text))
            {
                string action = instruction.Trim();
                if (action.Length == 0)
                {
                    continue;
                }

                int start = text.IndexOf(action, offset, StringComparison.Ordinal);
                offset = start + action.Length;
                int length;
                if (effects.Count > first && GainLifeLost.IsMatch(action)
                    && effects[^1].Kind is EffectKind.OpponentLifeLoss or EffectKind.TargetOpponentLifeLoss)
                {
                    effects[^1] = effects[^1] with { GainLifeLost = true };
                    length = action.Length;
                }
                else
                {
                    length = AddEffect(effects, timing, action, cardName, hasXCost, sourceEnters);
                }
                if (length > 0)
                {
                    spans.Add((start == 0 ? 0 : start + conditionLength, start + length + conditionLength));
                }
            }

            if (effects.Count > first)
            {
                reads.Add(lineIndex, spans);
                indexes.AddRange(Enumerable.Repeat(lineIndex, effects.Count - first));
            }

            for (int i = first; (charge > 0 || watchesEveryPlayer || endStepRule != EndStepRule.None) && i < effects.Count; i++)
            {
                EndStepRule rule = endStepRule == EndStepRule.None ? effects[i].EndStepRule : endStepRule;
                effects[i] = effects[i] with
                {
                    MinimumCharge = charge,
                    EndStepRule = rule,
                    WatchesEveryPlayer = watchesEveryPlayer && (timing != Trigger.EndStep || rule != EndStepRule.None),
                };
            }
        }

        lineIndexes = indexes.AsReadOnly();
        return effects.AsReadOnly();
    }

    /// <summary>Reads an intervening condition supported at the beginning of an end step.</summary>
    private static EndStepRule ReadEndStepCondition(string condition) => condition.ToLowerInvariant() switch
    {
        "if you put a counter on a creature this turn" => EndStepRule.CreatureCounterPlaced,
        "if a planeswalker entered the battlefield under your control this turn" => EndStepRule.PlaneswalkerEntered,
        "if there are thirty or more counters among artifacts and creatures you control" => EndStepRule.ThirtyCounters,
        _ => EndStepRule.None,
    };

    /// <summary>Rejects remaining conditional actions unless the draw parser recognizes the life-gain rider.</summary>
    private static bool HasUnknownEndStepCondition(string instruction)
    {
        if (!EndStepIf.IsMatch(instruction))
        {
            return false;
        }

        string action = instruction.Trim();
        Match draw = Draw.Match(action);
        return !draw.Success || !DrawLifeGained.IsMatch(action[draw.Length..]);
    }

    /// <summary>Separates the Oracle lines into abilities with modeled timing and charge requirements.</summary>
    internal static IEnumerable<(Trigger Timing, string Text, int Charge, int LineIndex, bool SourceEnters, bool WatchesEveryPlayer)> Abilities(
        IReadOnlyList<string> lines, string cardName, bool spacecraft, bool permanent)
    {
        int charge = 0;
        for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            string ability = ReadTier(lines[lineIndex], spacecraft, ref charge);

            if (permanent && (Activation.IsMatch(ability) || TapCreatures.IsMatch(ability) || ArtifactSearch.IsMatch(ability)
                || LegendaryCreatureMana.IsMatch(ability) || ability.Equals(ArtifactBlueManaLine, StringComparison.OrdinalIgnoreCase)
                || IsForeshadowActivation(cardName, ability) || (cardName == GhostCounsel && ability == GhostCounselDrain)))
            {
                yield return (Trigger.Activation, ability, charge, lineIndex, false, false);
                continue;
            }

            if (permanent && (HistoricFromTop.IsMatch(ability) || DiscardManaEffect(cardName, ability) is not null
                || IsInstantOrSorceryDiscount(ability)))
            {
                yield return (Trigger.Continuous, ability, charge, lineIndex, false, false);
                continue;
            }

            if (permanent && HistoricInvestigation.IsMatch(ability))
            {
                yield return (Trigger.HistoricCastOnceEachTurn, ability, charge, lineIndex, false, false);
                continue;
            }

            Match trigger = TriggerPrefix.Match(ability);
            if (!trigger.Success && TriggeredOrActivated.IsMatch(ability))
            {
                continue;
            }

            bool watchesEveryPlayer = false;
            Trigger? timing = trigger.Success
                ? GetTrigger(trigger.Groups["prefix"].Value, trigger.Groups["condition"].Value, cardName, out watchesEveryPlayer)
                : Trigger.Resolution;
            if (timing is not null && !KickedRider.IsMatch(trigger.Success ? trigger.Groups["effect"].Value : ability))
            {
                yield return (timing.Value, trigger.Success ? trigger.Groups["effect"].Value : ability, charge,
                    lineIndex, trigger.Success && timing == Trigger.Resolution, watchesEveryPlayer);
            }
        }
    }

    /// <summary>Reads a Spacecraft charge tier and returns the remaining ability text.</summary>
    internal static string ReadTier(string line, bool spacecraft, ref int charge)
    {
        if (spacecraft && GoldfishStation.TryTier(line, out int threshold, out string tierText))
        {
            charge = threshold;
            return tierText;
        }

        return line;
    }

    private static readonly Regex CombatKeyword = Pattern(
        @"^(?<name>double strike|lifelink|infect|toxic|prowess|exalted|battle cry|myriad|mobilize|afterlife|fabricate|deathtouch|indestructible)(?: (?<number>[0-9]{1,3}))?$");

    /// <summary>Adds the native effects represented by the combat keywords on the line.</summary>
    private static bool AddCombatKeywords(List<Effect> effects, List<int> indexes, string text, int charge, int lineIndex)
    {
        int first = effects.Count;
        foreach (string keyword in text.TrimEnd('.').Split(','))
        {
            Match match = CombatKeyword.Match(keyword.Trim());
            if (!match.Success)
            {
                continue;
            }

            EffectKind kind = match.Groups["name"].Value.ToLowerInvariant() switch
            {
                "double strike" => EffectKind.DoubleStrike,
                "lifelink" => EffectKind.Lifelink,
                "infect" => EffectKind.Infect,
                "deathtouch" => EffectKind.Deathtouch,
                "indestructible" => EffectKind.CombatIndestructible,
                "toxic" => EffectKind.Toxic,
                "prowess" => EffectKind.Prowess,
                "exalted" => EffectKind.Exalted,
                "battle cry" => EffectKind.BattleCry,
                "mobilize" => EffectKind.Mobilize,
                "myriad" => EffectKind.Myriad,
                "afterlife" => EffectKind.Afterlife,
                _ => EffectKind.Fabricate,
            };
            bool numbered = kind is EffectKind.Toxic or EffectKind.Mobilize or EffectKind.Afterlife or EffectKind.Fabricate;
            if (numbered != match.Groups["number"].Success)
            {
                continue;
            }

            Trigger trigger = kind switch
            {
                EffectKind.Prowess => Trigger.NoncreatureCast,
                EffectKind.Afterlife => Trigger.CreatureDies,
                EffectKind.Fabricate => Trigger.Resolution,
                _ => Trigger.Continuous,
            };
            effects.Add(new Effect(kind, trigger, numbered ? Count(match.Groups["number"].Value) : 1)
            { MinimumCharge = charge });
            indexes.Add(lineIndex);
        }

        return effects.Count != first;
    }

    /// <summary>Recognizes an instruction to put a land from hand onto the battlefield.</summary>
    private static Effect? LandPlacement(string text, Trigger timing)
    {
        Match match = LandsFromHand.Match(text);
        return match.Success
            ? new Effect(EffectKind.LandsFromHand, timing, Count(match.Groups["count"].Value))
            { LandsEnterTapped = match.Groups["tapped"].Success }
            : null;
    }

    /// <summary>Recognizes the fixed discount that applies to instant and sorcery spells.</summary>
    private static bool IsInstantOrSorceryDiscount(string text) =>
        text.TrimEnd('.').Equals("Instant and sorcery spells you cast cost {1} less to cast", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads the supported link between a discard trigger and its mana effect.</summary>
    private static EffectKind? DiscardManaEffect(string cardName, string text)
    {
        string ability = text.TrimEnd('.');
        if (cardName.Equals("Skirge Familiar", StringComparison.OrdinalIgnoreCase)
            && ability.Equals("Discard a card: Add {B}", StringComparison.OrdinalIgnoreCase))
        {
            return EffectKind.SkirgeDiscardMana;
        }

        return cardName.Equals("Bog Witch", StringComparison.OrdinalIgnoreCase)
            && ability.Equals("{B}, {T}, Discard a card: Add {B}{B}{B}", StringComparison.OrdinalIgnoreCase)
            ? EffectKind.BogWitchDiscardMana
            : null;
    }

    /// <summary>Identifies the native activation that spends foreshadow counters.</summary>
    private static bool IsForeshadowActivation(string cardName, string text) =>
        cardName.Equals("Ominous Seas", StringComparison.OrdinalIgnoreCase) && ForeshadowActivation.IsMatch(text);

    /// <summary>Recognizes a supported instruction and appends its native effect.</summary>
    private static int AddEffect(List<Effect> effects, Trigger timing, string text, string cardName, bool hasXCost, bool sourceEnters = false)
    {
        if (timing == Trigger.EndStep)
        {
            if (text.Equals("draw a card for each opponent who drew two or more cards this turn", StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(new Effect(EffectKind.Draw, timing, 1) { EndStepRule = EndStepRule.OpponentDraws });
                return text.Length;
            }

            if (text.Equals("create a Treasure token for each opponent who had two or more lands enter the battlefield under their control this turn",
                StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(new Effect(EffectKind.Treasure, timing, 1) { EndStepRule = EndStepRule.OpponentLandEntries });
                return text.Length;
            }
        }

        if (timing == Trigger.OwnCardDiscarded
            && text.Equals("this enchantment deals 1 damage to any target and you gain 1 life", StringComparison.OrdinalIgnoreCase))
        {
            effects.Add(new Effect(EffectKind.TargetOpponentLifeLoss, timing, 1) { DrainLifeGain = 1 });
            return text.Length;
        }

        if (timing == Trigger.AnyCardDiscarded && text.Equals("you may gain 1 life", StringComparison.OrdinalIgnoreCase))
        {
            effects.Add(new Effect(EffectKind.LifeGain, timing, 1));
            return text.Length;
        }

        if (cardName.Equals("Tinybones, Pocket Nuisance", StringComparison.OrdinalIgnoreCase))
        {
            if (timing == Trigger.Resolution && sourceEnters && text.Equals("each opponent discards a card", StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(new Effect(EffectKind.OpponentsDiscard, timing, 1));
                return text.Length;
            }

            if (timing == Trigger.DiscardBatch && text.Equals("Tinybones deals 1 damage to each opponent", StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(new Effect(EffectKind.OpponentLifeLoss, timing, 1));
                return text.Length;
            }
        }

        if (timing == Trigger.ClueSacrificed && cardName.Equals("Martha Jones", StringComparison.OrdinalIgnoreCase)
            && text.Equals("Martha Jones and up to one other target creature can't be blocked this turn", StringComparison.OrdinalIgnoreCase))
        {
            effects.Add(new Effect(EffectKind.MarthaClueEvasion, timing, 1));
            return text.Length;
        }

        if (cardName.Equals("Astrid Peth", StringComparison.OrdinalIgnoreCase))
        {
            if (timing == Trigger.EntersOrAttacks && text.Equals("create a Food token", StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(new Effect(EffectKind.Food, timing, 1));
                return text.Length;
            }

            if (timing == Trigger.ClueSacrificed && text.Equals("Astrid Peth explores", StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(new Effect(EffectKind.Explore, Trigger.ClueSacrificed, 1));
                effects.Add(new Effect(EffectKind.Explore, Trigger.TokenSacrificed, 1) { TokenType = GoldfishTokenType.Food });
                return text.Length;
            }
        }

        if (cardName.Equals("The Third Doctor", StringComparison.OrdinalIgnoreCase))
        {
            if (timing == Trigger.Resolution && !sourceEnters
                && text.TrimEnd('.').Equals("The Third Doctor gets +1/+1 for each noncreature token you control", StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(new Effect(EffectKind.NoncreatureTokenPump, Trigger.Continuous, 1));
                return text.Length;
            }

            if (timing == Trigger.Resolution && sourceEnters
                && text.TrimEnd('.').Equals("create your choice of a Clue token, a Food token, or a Treasure token", StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(new Effect(EffectKind.ChooseClueFoodTreasure, timing, 1));
                return text.Length;
            }
        }

        if (cardName.Equals("Rosie Cotton of South Lane", StringComparison.OrdinalIgnoreCase))
        {
            if (timing == Trigger.Resolution && sourceEnters && text.Equals("create a Food token", StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(new Effect(EffectKind.Food, timing, 1));
                return text.Length;
            }

            if (timing == Trigger.AnyTokenMade
                && text.Equals("put a +1/+1 counter on target creature you control other than Rosie Cotton", StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(new Effect(EffectKind.OtherCreatureCounter, timing, 1));
                return text.Length;
            }
        }

        if (timing == Trigger.CardDrawn && cardName.Equals("Ominous Seas", StringComparison.OrdinalIgnoreCase)
            && ForeshadowCounter.IsMatch(text))
        {
            effects.Add(new Effect(EffectKind.ForeshadowCounter, timing, 1));
            return text.Length;
        }

        if (timing == Trigger.Landfall && text.Equals("add one mana of any color", StringComparison.OrdinalIgnoreCase))
        {
            effects.Add(new Effect(EffectKind.ColoredMana, timing, 1));
            return text.Length;
        }

        if (cardName.Equals("Nuka-Cola Vending Machine", StringComparison.OrdinalIgnoreCase))
        {
            if (timing == Trigger.Activation && text.Equals("create a Food token", StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(new Effect(EffectKind.Food, timing, 1));
                return text.Length;
            }

            if (timing == Trigger.TokenSacrificed && text.Equals("create a tapped Treasure token", StringComparison.OrdinalIgnoreCase))
            {
                effects.Add(new Effect(EffectKind.Treasure, timing, 1)
                {
                    TokensEnterTapped = true,
                    TokenType = GoldfishTokenType.Food,
                });
                return text.Length;
            }
        }

        if (timing == Trigger.Resolution
            && text.Equals("If you would create a Clue, Food, or Treasure token, instead create one of each", StringComparison.OrdinalIgnoreCase))
        {
            effects.Add(new Effect(EffectKind.ReplaceClueFoodTreasure, Trigger.Continuous, 0));
            return text.Length;
        }

        if (timing == Trigger.Resolution
            && text.Equals("If you would create a Food token, instead create a Food token and a Treasure token", StringComparison.OrdinalIgnoreCase))
        {
            effects.Add(new Effect(EffectKind.ReplaceFoodWithFoodAndTreasure, Trigger.Continuous, 0));
            return text.Length;
        }

        if (timing == Trigger.OtherNontokenCreatureEnters && text.Equals("create a Food token", StringComparison.OrdinalIgnoreCase))
        {
            effects.Add(new Effect(EffectKind.Food, timing, 1));
            return text.Length;
        }

        if (timing == Trigger.Landfall && text.Equals("create a Food token or a Treasure token", StringComparison.OrdinalIgnoreCase))
        {
            // The goldfish pilot picks the mana option when the landfall trigger resolves.
            effects.Add(new Effect(EffectKind.Treasure, timing, 1));
            return text.Length;
        }

        if (timing == Trigger.Resolution && text.Equals("Lands you control enter untapped", StringComparison.OrdinalIgnoreCase))
        {
            effects.Add(new Effect(EffectKind.UntappedLands, Trigger.Continuous, 0));
            return text.Length;
        }

        if (text.Equals("each opponent gets a poison counter", StringComparison.OrdinalIgnoreCase))
        {
            effects.Add(new Effect(EffectKind.PoisonEachOpponent, timing, 1));
            return text.Length;
        }

        if (text.Equals("investigate", StringComparison.OrdinalIgnoreCase)
            || text.Equals("proliferate", StringComparison.OrdinalIgnoreCase))
        {
            EffectKind kind = text.Equals("investigate", StringComparison.OrdinalIgnoreCase)
                ? EffectKind.Investigate : EffectKind.Proliferate;
            effects.Add(new Effect(kind, timing, 1));
            return text.Length;
        }

        if (timing == Trigger.Resolution && text.Equals("If you would proliferate, proliferate twice instead", StringComparison.OrdinalIgnoreCase))
        {
            effects.Add(new Effect(EffectKind.DoubleProliferate, Trigger.Continuous, 0));
            return text.Length;
        }

        string explorerName = ShortName(cardName);
        if (timing != Trigger.Resolution || sourceEnters)
        {
            if (text.Equals("this creature explores", StringComparison.OrdinalIgnoreCase)
                || text.Equals(explorerName + " explores", StringComparison.OrdinalIgnoreCase)
                || (sourceEnters && text.Equals("it explores", StringComparison.OrdinalIgnoreCase)))
            {
                effects.Add(new Effect(EffectKind.Explore, timing, 1));
                return text.Length;
            }
        }

        Match targetCharge = TargetCharge.Match(text);
        if (targetCharge.Success)
        {
            effects.Add(new Effect(EffectKind.TargetCharge, timing, Count(targetCharge.Groups["count"].Value)));
            return text.Length;
        }

        Match sourceCounter = SourceCounter.Match(text);
        string target = sourceCounter.Groups["target"].Value;
        string name = cardName.Split(" // ")[0];
        if (sourceCounter.Success && (target.Equals(name, StringComparison.OrdinalIgnoreCase)
            || target.Equals(ShortName(name), StringComparison.OrdinalIgnoreCase)
            || target.Equals("this creature", StringComparison.OrdinalIgnoreCase)
            || (target.Equals("it", StringComparison.OrdinalIgnoreCase)
                && (sourceEnters || timing is Trigger.EntersOrAttacks or Trigger.SelfAttack or Trigger.CombatDamage))))
        {
            effects.Add(new Effect(EffectKind.SourceCounter, timing, Count(sourceCounter.Groups["count"].Value)));
            return text.Length;
        }

        if (LandPlacement(text, timing) is { } lands)
        {
            effects.Add(lands);
            return text.Length;
        }

        if (timing == Trigger.Resolution && LandsFromTop.IsMatch(text))
        {
            effects.Add(new Effect(EffectKind.LandsFromTop, Trigger.Continuous, 0));
            return text.Length;
        }

        Match lifeLoss = LifeLoss.Match(text);
        Match lifeGain = LifeGain.Match(text);
        Match targetDrain = TargetDrain.Match(text);
        Match discover = Discover.Match(text);
        if (lifeLoss.Success || lifeGain.Success || discover.Success)
        {
            Match match = lifeLoss.Success ? lifeLoss : lifeGain.Success ? lifeGain : discover;
            EffectKind kind = lifeLoss.Success ? EffectKind.LifeLoss : lifeGain.Success ? EffectKind.LifeGain : EffectKind.Discover;
            effects.Add(new Effect(kind, timing, Count(match.Groups["count"].Value)));
            return match.Length;
        }

        if (timing == Trigger.Resolution && AdditionalLand.IsMatch(text))
        {
            effects.Add(new Effect(EffectKind.AdditionalLand, Trigger.Continuous, 1));
            return text.Length;
        }

        Match draw = Draw.Match(text);
        Match drawLoss = draw.Success ? DrawLifeLoss.Match(text[draw.Length..]) : Match.Empty;
        int drawEnd = draw.Length + drawLoss.Length;
        Match treasure = Treasure.Match(text);
        int readEnd = treasure.Length;
        if (treasure.Success)
        {
            effects.Add(new Effect(EffectKind.Treasure, timing, Count(treasure.Groups["count"].Value)) { AmountFromX = hasXCost && IsX(treasure, "count") });
        }

        Match tokens = Tokens.Match(text);
        Match drain = Drain.Match(text);
        Match pump = Pump.Match(text);
        if (!pump.Success)
        {
            pump = TeamPump.Match(text);
        }

        if (timing == Trigger.CombatDamage)
        {
            Match damageDraw = DamageDraw.Match(text);
            if (damageDraw.Success)
            {
                effects.Add(new Effect(EffectKind.Draw, timing, 0) { AmountFromDamage = true });
            }
            else if (draw.Success)
            {
                effects.Add(new Effect(EffectKind.Draw, timing, Count(draw.Groups["count"].Value))
                { DrawLifeLoss = drawLoss.Success ? Count(drawLoss.Groups["count"].Value) : 0 });
            }

            return Math.Max(readEnd, Math.Max(damageDraw.Length, drawEnd));
        }

        int charge = GoldfishStation.SelfCharge(text, cardName, out int chargeEnd);
        if (charge > 0)
        {
            effects.Add(new Effect(EffectKind.Charge, timing, charge));
        }
        Match counters = CounterPump.Match(text);
        if (draw.Success)
        {
            Match lifeGained = timing == Trigger.EndStep ? DrawLifeGained.Match(text[draw.Length..]) : Match.Empty;
            drawEnd += lifeGained.Length;
            effects.Add(new Effect(EffectKind.Draw, timing, Count(draw.Groups["count"].Value))
            {
                AmountFromX = hasXCost && IsX(draw, "count"),
                DrawLifeLoss = drawLoss.Success ? Count(drawLoss.Groups["count"].Value) : 0,
                MinimumLifeGained = lifeGained.Success ? Count(lifeGained.Groups["count"].Value) : 0,
            });
        }

        if (tokens.Success)
        {
            effects.Add(new Effect(EffectKind.Tokens, timing, Count(tokens.Groups["count"].Value),
                TokenPower: Count(tokens.Groups["power"].Value))
            {
                AmountFromX = hasXCost && IsX(tokens, "count"),
                Toughness = Count(tokens.Groups["toughness"].Value),
                TokenSubtypes = TypedToken.Match(tokens.Value[(tokens.Groups["power"].Index - tokens.Index)..]).Groups["types"]
                    .Value,
            });
        }

        if (targetDrain.Success)
        {
            drain = targetDrain;
        }

        int drainEnd = drain.Index + drain.Length;
        if (drain.Success)
        {
            Match gain = DrainGain.Match(text[drainEnd..]);
            effects.Add(new Effect(targetDrain.Success ? EffectKind.TargetOpponentLifeLoss : EffectKind.OpponentLifeLoss,
                timing, Count(drain.Groups["count"].Value))
            {
                AmountFromX = hasXCost && IsX(drain, "count"),
                DrainLifeGain = gain.Groups["count"].Success ? Count(gain.Groups["count"].Value) : 0,
                GainLifeLost = gain.Groups["lost"].Success,
            });
            drainEnd += gain.Length;
        }

        if (counters.Success)
        {
            bool countIsX = IsX(counters, "count");
            const string powerClause = ", where X is ";
            bool fromSourcePower = false;
            if (countIsX && text.AsSpan(counters.Length).StartsWith(powerClause, StringComparison.OrdinalIgnoreCase))
            {
                string definition = text[(counters.Length + powerClause.Length)..].Replace('’', '\'');
                fromSourcePower = definition.Equals("this creature's power", StringComparison.OrdinalIgnoreCase)
                    || definition.Equals(name.Replace('’', '\'') + "'s power", StringComparison.OrdinalIgnoreCase)
                    || definition.Equals(ShortName(name).Replace('’', '\'') + "'s power", StringComparison.OrdinalIgnoreCase);
                if (fromSourcePower)
                {
                    readEnd = text.Length;
                }
            }

            effects.Add(new Effect(EffectKind.TeamPump, timing, Count(counters.Groups["count"].Value))
            {
                AmountFromX = hasXCost && countIsX && !fromSourcePower,
                AmountFromSourcePower = fromSourcePower,
            });
        }

        if (pump.Success)
        {
            bool temporary = pump.Groups["temporary"].Success;
            // An untriggered, lasting anthem only applies while its source is in play.
            Trigger pumpTiming = timing == Trigger.Resolution && !temporary ? Trigger.Continuous : timing;
            effects.Add(new Effect(EffectKind.TeamPump, pumpTiming, Count(pump.Groups["power"].Value),
                UntilEndOfTurn: temporary)
            {
                ExcludesSource = pump.Groups["other"].Success,
                SpacecraftOnly = pump.Groups["ship"].Success,
                AmountFromX = hasXCost && IsX(pump, "power"),
                Toughness = int.TryParse(pump.Groups["toughness"].Value, out int toughness) ? toughness : 0,
            });
        }

        return Math.Max(Math.Max(Math.Max(readEnd, chargeEnd), Math.Max(drawEnd, tokens.Length)),
            Math.Max(Math.Max(drainEnd, counters.Length), pump.Length));
    }

    /// <summary>Maps a recognized Oracle condition to the event on which it fires.</summary>
    private static Trigger? GetTrigger(string prefix, string condition, string cardName, out bool watchesEveryPlayer)
    {
        condition = condition.ToLowerInvariant();
        watchesEveryPlayer = condition is "the beginning of each upkeep" or "the beginning of each player's upkeep"
            or "a creature enters" or "a creature enters the battlefield"
            or "another creature enters" or "another creature enters the battlefield";
        if (prefix.Equals("at ", StringComparison.OrdinalIgnoreCase))
        {
            watchesEveryPlayer |= condition == "the beginning of each end step";
            return condition switch
            {
                "the beginning of your upkeep" or "the beginning of each upkeep"
                    or "the beginning of each player's upkeep" => Trigger.TurnStart,
                "the beginning of combat on your turn" or "the beginning of each combat" => Trigger.CombatStart,
                "the beginning of your end step" or "the beginning of each end step" => Trigger.EndStep,
                _ => null,
            };
        }

        string subject = cardName.ToLowerInvariant().Split(" // ")[0];
        string shortName = ShortName(subject);
        bool self = condition.StartsWith(subject + " ", StringComparison.Ordinal)
            || condition.StartsWith(shortName + " ", StringComparison.Ordinal)
            || condition.StartsWith("this ", StringComparison.Ordinal);
        if (condition == "you discard a card" && subject == "feast of sanity")
        {
            return Trigger.OwnCardDiscarded;
        }

        if (condition == "a player discards a card" && subject == "confessor")
        {
            return Trigger.AnyCardDiscarded;
        }

        if (condition == "a player discards one or more cards" && subject == "tinybones, pocket nuisance")
        {
            return Trigger.DiscardBatch;
        }

        if (condition == "one or more tokens you control enter" && subject == "mister fantastic, reed richards")
        {
            return Trigger.TokenBatchEntered;
        }

        if (condition == "an opponent draws a card" && subject == "smothering tithe")
        {
            return Trigger.OpponentDrawsCard;
        }

        if (condition == "you sacrifice a food" && subject == "nuka-cola vending machine")
        {
            return Trigger.TokenSacrificed;
        }

        if (condition == "you sacrifice a clue" || (condition == "you sacrifice a clue or food" && subject == "astrid peth"))
        {
            return Trigger.ClueSacrificed;
        }

        if (condition == "a token you control enters" && subject == "belladonna took")
        {
            return Trigger.AnyTokenMade;
        }

        if (condition is "a commander you control enters or attacks" or "a commander you control enters the battlefield or attacks")
        {
            return Trigger.CommanderEntersOrAttacks;
        }

        Match charge = FirstCharge.Match(condition);
        string charged = charge.Groups["subject"].Value;
        if (charge.Success && (charged == subject || charged == shortName || charged.StartsWith("this ", StringComparison.Ordinal)))
        {
            return Trigger.FirstCharge;
        }

        if (self && (condition.EndsWith(" enters and at the beginning of your upkeep", StringComparison.Ordinal)
            || condition.EndsWith(" enters the battlefield and at the beginning of your upkeep", StringComparison.Ordinal)))
        {
            return Trigger.EntersAndUpkeep;
        }

        if (self && (condition.EndsWith(" enters or attacks", StringComparison.Ordinal)
            || condition.EndsWith(" enters the battlefield or attacks", StringComparison.Ordinal)))
        {
            return Trigger.EntersOrAttacks;
        }

        if (self && condition.EndsWith(" or another creature you control dies", StringComparison.Ordinal))
        {
            return Trigger.CreatureDies;
        }

        if (cardName.Equals("Rosie Cotton of South Lane", StringComparison.OrdinalIgnoreCase))
        {
            if (condition == "rosie cotton enters")
            {
                return Trigger.Resolution;
            }

            if (condition == "you create a token")
            {
                return Trigger.AnyTokenMade;
            }
        }

        if (self && Entry.IsMatch(condition))
        {
            return Trigger.Resolution;
        }

        if (self && condition.EndsWith(" deals combat damage to a player", StringComparison.Ordinal))
        {
            return Trigger.CombatDamage;
        }

        if (self && Attack.IsMatch(condition))
        {
            return Trigger.SelfAttack;
        }

        return condition switch
        {
            "you attack" or "one or more creatures you control attack" or "a creature you control attacks" => Trigger.TeamAttack,
            "a creature you control dies" => Trigger.CreatureDies,
            "another creature you control dies" => Trigger.OtherCreatureDies,
            "a creature you control enters" or "a creature enters" or "a creature enters the battlefield"
                or "a creature enters under your control" or "a creature enters the battlefield under your control" => Trigger.CreatureEnters,
            "another creature you control enters" or "another creature enters" or "another creature enters the battlefield"
                or "another creature enters under your control" or "another creature enters the battlefield under your control" => Trigger.OtherCreatureEnters,
            "another nontoken creature you control enters" => Trigger.OtherNontokenCreatureEnters,
            "you draw a card" => Trigger.CardDrawn,
            "you draw your second card each turn" => Trigger.SecondCardDrawn,
            "you gain life" => Trigger.LifeGained,
            "you cast a creature spell" => Trigger.CreatureCast,
            "you cast a creature or spacecraft spell" => Trigger.CreatureOrSpacecraftCast,
            "you cast a spell" => Trigger.SpellCast,
            "you cast a legendary spell" => Trigger.LegendarySpellCast,
            "you cast an instant or sorcery spell" => Trigger.InstantOrSorceryCast,
            "you cast a noncreature spell" => Trigger.NoncreatureCast,
            "a land enters the battlefield under your control" or "a land you control enters" => Trigger.Landfall,
            _ => null,
        };
    }

    /// <summary>Converts the named card types into a mask for rule matching.</summary>
    internal static CardType Types(string text)
    {
        CardType types = CardType.None;
        foreach (string word in text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            types |= word.ToLowerInvariant() switch
            {
                "creature" => CardType.Creature,
                "artifact" => CardType.Artifact,
                "enchantment" => CardType.Enchantment,
                "instant" => CardType.Instant,
                "sorcery" => CardType.Sorcery,
                "land" => CardType.Land,
                "spacecraft" => CardType.Spacecraft,
                "aura" => CardType.Aura,
                "equipment" => CardType.Equipment,
                _ => CardType.None,
            };
        }

        return types;
    }

    /// <summary>Checks whether a matched amount is expressed using the variable X.</summary>
    private static bool IsX(Match match, string group) =>
        match.Groups[group].Value.Equals("X", StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets the short form used to refer to the card within its own Oracle text.</summary>
    internal static string ShortName(string name) => name.Split(',')[0];

    /// <summary>Converts a supported numeric word or digit sequence into its value.</summary>
    internal static int Count(string text) => text.ToLowerInvariant() switch
    {
        "a" or "an" or "one" => 1,
        "two" or "x" => 2,
        "three" => 3,
        "four" => 4,
        "five" => 5,
        "six" => 6,
        "seven" => 7,
        "eight" => 8,
        "nine" => 9,
        "ten" => 10,
        _ => int.Parse(text, CultureInfo.InvariantCulture),
    };
}
