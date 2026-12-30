using System.Security.Cryptography;
using System.Text.Json;
using DeckFlow.Core.Manabase;

namespace DeckFlow.Core.Agent;

/// <summary>Simulates one sealed package in one deck version and returns descriptive trial shares.</summary>
/// <remarks>
/// Each trial expands the deck into canonical card IDs and copy indices, with commanders in the
/// command zone. FNV-1a over the seed block and trial index seeds System.Random. Fisher-Yates
/// shuffles the full library. Draw seven, apply the default Commander land and ramp keep rule, and append bottomed
/// cards to the end of the library. Every trial draws on turn one.
/// Each turn draws a card and plays one land, preferring an untapped land that produces a color
/// for the cheapest currently unaffordable package spell, then any untapped land, then a tapped land.
/// The casting loop spends the turn's mana on the cheapest nonland producers first, then draw spells
/// and eligible tutors, then the cheapest package spells, then a ritual immediately followed by the
/// package spell it enables, then the cheapest other spell. Ties follow deck input and copy order.
/// A tutor fetches the first missing package card matching its restriction, moves it to its named
/// destination, and reshuffles the remaining library. Commander spells pay two extra generic mana
/// per previous command-zone cast. Never-cast cards cannot be cast. Instant and sorcery package
/// pieces are held for assembly and priced against the mana remaining at the end of the turn.
/// Sources choose one mana option when spent. Rocks can produce on arrival and dorks from the next
/// turn. Assembly requires each package copy in hand or on the battlefield, with commander pieces
/// counting on the battlefield only. A final affordability check uses the remaining mana and prices
/// only package copies that still need to be cast. Cost requirements use the Core mana parser's
/// existing treatment of hybrid, variable, and snow symbols.
/// Land screw checks battlefield lands against K minus one at turn K, capped at turn five. Flood
/// checks hand and battlefield lands against the final turn plus two. Mean mana samples the pool
/// after the land drop and before any casts.
/// </remarks>
public static class AgentGoldfishSimulator
{
    /// <summary>Simulator version recorded on every goldfish result and evidence fingerprint.</summary>
    public const string SimulatorVersion = "deckflow-goldfish/1";
    /// <summary>Fixed play/draw setting: every trial draws on turn 1.</summary>
    public const string PlayDraw = "draw-on-turn-1";

    private const int OpeningHandSize = 7;
    private const int LandScrewTurn = 5;
    private const int LandScrewAllowance = 1;
    private const int LandFloodAllowance = 2;
    private const int CommanderTax = 2;

    /// <summary>Runs all seeded trials for the supplied revision and sealed settings.</summary>
    public static AgentGoldfishResult Simulate(
        IReadOnlyList<AgentGoldfishDeckCard> deck,
        IReadOnlyCollection<Guid> commanderCardIds,
        AgentRequiredPackage package,
        AgentGoldfishSettings settings,
        string versionLabel)
    {
        var prepared = new PreparedDeck(deck, commanderCardIds, package);
        int[] castableByTurn = new int[settings.MaximumTurn];
        double[][] manaByTurn = new double[settings.MaximumTurn][];
        for (int turn = 0; turn < manaByTurn.Length; turn++)
        {
            manaByTurn[turn] = new double[settings.TrialCount];
        }

        int assembled = 0;
        int castable = 0;
        int mulligans = 0;
        int screw = 0;
        int flood = 0;
        for (int trial = 0; trial < settings.TrialCount; trial++)
        {
            var random = new Random(TrialSeed(settings.SeedBlock, trial));
            TrialState state = prepared.Start(random);
            TrialResult result = state.Play(settings.MaximumTurn);
            bool everCastable = false;
            for (int turn = 0; turn < result.Turns.Count; turn++)
            {
                TrialTurn observation = result.Turns[turn];
                manaByTurn[turn][trial] = observation.ManaAvailable;
                everCastable |= observation.Castable;
                if (everCastable)
                {
                    castableByTurn[turn]++;
                }
            }

            assembled += result.FirstAssembledTurn.HasValue ? 1 : 0;
            castable += everCastable ? 1 : 0;
            mulligans += result.Mulliganed ? 1 : 0;
            screw += result.LandScrew ? 1 : 0;
            flood += result.LandFlood ? 1 : 0;
        }

        // Computes a trial count as a fraction of the sample.
        AgentGoldfishProportion Share(int count) => new(
            (double)count / settings.TrialCount, AgentGoldfishInterval.WilsonScore95(count, settings.TrialCount));

        AgentGoldfishCoverage coverage = AgentGoldfishCoverage.Build(
            deck.Select(card => new AgentCardQuantity { CardId = card.CardId, Quantity = card.Quantity }).ToArray(),
            prepared.Models.Select(model => model.ParseResult).ToArray());
        return new AgentGoldfishResult(
            versionLabel, package.Id, settings.TrialCount, settings.MaximumTurn, settings.SeedBlock, SimulatorVersion,
            PlayDraw, coverage.Unmodeled, coverage.PartiallyModeled,
            Array.AsReadOnly(castableByTurn.Select((count, index) =>
            {
                AgentGoldfishProportion share = Share(count);
                return new AgentGoldfishTurnProportion(index + 1, share.Proportion, share.Interval);
            }).ToArray()),
            Share(castable), Share(assembled - castable), Share(settings.TrialCount - assembled),
            Share(mulligans), Share(screw), Share(flood),
            Array.AsReadOnly(manaByTurn.Select((samples, index) => new AgentGoldfishTurnMana(
                index + 1, samples.Average(), AgentGoldfishInterval.NormalApproximation95(samples))).ToArray()),
            Fingerprint(deck, prepared.Models, commanderCardIds, package, settings, versionLabel))
        {
            CardEffects = Array.AsReadOnly(prepared.Library.Concat(prepared.Commanders)
                .Where(card => card.Model.Effects.Count > 0)
                .OrderBy(card => card.Order)
                .Select(card => new AgentGoldfishCardEffects(card.Identity, card.Model.Effects))
                .ToArray())
        };
    }

    /// <summary>Holds the fixed inputs for one reproducible trial.</summary>
    internal sealed record TrialSetup(
        IReadOnlyList<AgentGoldfishCardCopy> Library,
        IReadOnlyList<AgentGoldfishCardCopy> Hand,
        IReadOnlyList<AgentGoldfishCardCopy> Battlefield,
        IReadOnlyDictionary<Guid, int>? CommanderCasts = null,
        int? KeptHandSize = null);

    /// <summary>Captures the trial’s state at a turn boundary.</summary>
    internal sealed record TrialTurn(bool Assembled, bool Castable, int ManaAvailable, int ManaRemaining);

    /// <summary>Stores the outcomes measured during one trial.</summary>
    internal sealed record TrialResult(
        IReadOnlyList<TrialTurn> Turns, int? FirstAssembledTurn, bool Mulliganed, bool LandScrew, bool LandFlood);

    /// <summary>Plays supplied zones in their given order. A supplied keep size applies the usual bottoming.</summary>
    internal static TrialResult RunTrial(
        IReadOnlyList<AgentGoldfishDeckCard> deck,
        IReadOnlyCollection<Guid> commanderCardIds,
        AgentRequiredPackage package,
        int maximumTurn,
        TrialSetup setup)
    {
        var prepared = new PreparedDeck(deck, commanderCardIds, package);
        Dictionary<AgentGoldfishCardCopy, Card> cards = prepared.Library.Concat(prepared.Commanders)
            .ToDictionary(card => card.Identity);
        List<Card> library = setup.Library.Select(copy => cards[copy]).ToList();
        List<Card> hand = setup.Hand.Select(copy => cards[copy]).ToList();
        if (setup.KeptHandSize is { } keep)
        {
            BottomToKeep(hand, library, keep);
        }

        return new TrialState(prepared, library, hand, setup.Battlefield.Select(copy => cards[copy]),
            setup.CommanderCasts, new Random(TrialSeed(0, 0)), setup.KeptHandSize.HasValue).Play(maximumTurn);
    }

    /// <summary>Builds a stable identity for the input used by the trial.</summary>
    private static string Fingerprint(
        IReadOnlyList<AgentGoldfishDeckCard> deck,
        IReadOnlyList<CardModel> models,
        IReadOnlyCollection<Guid> commanderCardIds,
        AgentRequiredPackage package,
        AgentGoldfishSettings settings,
        string versionLabel)
    {
        var input = new
        {
            VersionLabel = versionLabel,
            Settings = settings,
            Commanders = commanderCardIds.Order().ToArray(),
            Package = new { package.Id, package.Cards },
            Deck = deck.Select((card, index) =>
            {
                AgentCardFaceFacts? face = card.Facts?.Faces?.FirstOrDefault();
                return new
                {
                    card.CardId,
                    card.Quantity,
                    card.NeverCast,
                    ManaCost = face is null ? card.Facts?.ManaCost : face.ManaCost,
                    TypeLine = face is null ? card.Facts?.TypeLine : face.TypeLine,
                    OracleText = face is null ? card.Facts?.OracleText : face.OracleText,
                    ParsedCardId = models[index].ParseResult.CardId,
                    models[index].ParseResult.Status,
                    models[index].LandSource,
                    Effects = models[index].Effects.Select(effect => new
                    {
                        Kind = effect.GetType().Name,
                        Parameters = (object)effect
                    })
                };
            })
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input)));
    }

    /// <summary>Derives a reproducible random seed for the trial index.</summary>
    private static int TrialSeed(int block, int trial)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (int value in new[] { block, trial })
            {
                for (int shift = 0; shift < 32; shift += 8)
                {
                    hash = (hash ^ (byte)(value >> shift)) * 16777619;
                }
            }

            return (int)hash;
        }
    }

    /// <summary>Randomizes library order using the trial’s random stream.</summary>
    private static void Shuffle<T>(IList<T> cards, Random random)
    {
        for (int i = cards.Count - 1; i > 0; i--)
        {
            int other = random.Next(i + 1);
            (cards[i], cards[other]) = (cards[other], cards[i]);
        }
    }

    /// <summary>Bottoms excess cards after choosing to keep a mulligan.</summary>
    private static void BottomToKeep(List<Card> hand, List<Card> library, int keep)
    {
        Card[] bottom = hand.OrderBy(card => card.Model.IsLand)
            .ThenByDescending(card => card.Model.ManaValue)
            .Take(Math.Max(0, hand.Count - keep))
            .ToArray();
        foreach (Card card in bottom)
        {
            hand.Remove(card);
            library.Add(card);
        }
    }

    /// <summary>Represents a card instance used in the trial.</summary>
    private sealed record Card(AgentGoldfishCardCopy Identity, int Order, CardModel Model, bool IsCommander)
    {
        internal Guid Id => Identity.CardId;
    }

    /// <summary>Caches card characteristics shared across trials.</summary>
    private sealed class CardModel
    {
        /// <summary>Extracts the characteristics used for play and search decisions.</summary>
        internal CardModel(AgentGoldfishDeckCard card, ManaSource? source, OneShotMana? oneShot)
        {
            AgentCardFaceFacts? face = card.Facts?.Faces?.FirstOrDefault();
            string? manaCost = face is null ? card.Facts?.ManaCost : face.ManaCost;
            string? typeLine = face is null ? card.Facts?.TypeLine : face.TypeLine;
            string[] typeParts = (typeLine ?? "").Split(['—', '–'], 2);
            Types = typeParts[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            LandSubtypes = typeParts.Length == 2 ? typeParts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries) : [];
            ParsedManaCost cost = ManaCostParser.Parse(manaCost);
            ManaValue = cost.ManaValue;
            Pips = cost.Pips.SelectMany(pip => Enumerable.Repeat(pip.Key, pip.Value)).ToArray();
            ParseResult = AgentGoldfishManabase.Apply(card, source, oneShot, HasType("Creature"));
            LandSource = source is { IsLand: true } ? source : null;
            AgentGoldfishManaProducer[] producers = Effects.OfType<AgentGoldfishManaProducer>().ToArray();
            Producer = producers.FirstOrDefault();
            ManaOptions = producers.SelectMany(producer => producer.ColorOptions.Select(option => option.Count == 1
                ? Enumerable.Repeat(option[0], producer.Amount).ToArray()
                : option.ToArray())).Where(option => option.Length > 0).ToArray();
            IsLand = LandSource is not null || HasType("Land") || Producer?.Kind == AgentGoldfishProducerKind.Land;
            IsPermanent = !HasType("Instant") && !HasType("Sorcery");
            HasManaCost = !string.IsNullOrWhiteSpace(manaCost);
            IsCastableSpell = !IsLand && !card.NeverCast && HasManaCost;
            Draws = Effects.OfType<AgentGoldfishDraw>().Any();
            Tutors = Effects.OfType<AgentGoldfishTutor>().ToArray();
            Ritual = Effects.OfType<AgentGoldfishRitual>().FirstOrDefault();
        }

        private string[] Types { get; }
        private string[] LandSubtypes { get; }
        internal int ManaValue { get; }
        internal ManaColor[] Pips { get; }
        internal AgentGoldfishParseResult ParseResult { get; }
        internal IReadOnlyList<AgentGoldfishEffect> Effects => ParseResult.Effects;
        internal ManaSource? LandSource { get; }
        internal AgentGoldfishManaProducer? Producer { get; }
        internal ManaColor[][] ManaOptions { get; }
        internal bool IsLand { get; }
        internal bool IsPermanent { get; }
        internal bool IsCastableSpell { get; }
        internal bool HasManaCost { get; }
        internal bool Draws { get; }
        internal AgentGoldfishTutor[] Tutors { get; }
        internal AgentGoldfishRitual? Ritual { get; }

        /// <summary>Tests the card for the requested type.</summary>
        internal bool HasType(string type) => Types.Contains(type, StringComparer.OrdinalIgnoreCase);
        /// <summary>Checks whether the card has the land subtype a search requires.</summary>
        internal bool HasLandSubtype(string type) => LandSubtypes.Contains(type, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Stores the precomputed deck model used to start trials.</summary>
    private sealed class PreparedDeck
    {
        /// <summary>Prepares the deck’s card models for repeated games.</summary>
        internal PreparedDeck(
            IReadOnlyList<AgentGoldfishDeckCard> deck,
            IReadOnlyCollection<Guid> commanderCardIds,
            AgentRequiredPackage package)
        {
            var library = new List<Card>();
            var commanders = new List<Card>();
            var nextIndex = new Dictionary<Guid, int>();
            var commanderIds = commanderCardIds.ToHashSet();
            int order = 0;
            ManabaseDeck manabase = AgentGoldfishManabase.Classify(deck, commanderIds);
            var sources = manabase.Sources.Where(source => !source.IsConditional)
                .ToLookup(source => source.Name);
            // Why: The goldfish simulator does not model ritual conditions.
            var oneShots = manabase.OneShots.Where(oneShot => oneShot.Condition == OneShotManaCondition.None)
                .ToLookup(oneShot => oneShot.Name);
            Models = deck.Select(entry =>
            {
                string key = entry.CardId.ToString("D");
                return new CardModel(entry, sources[key].FirstOrDefault(), oneShots[key].FirstOrDefault());
            }).ToArray();

            foreach ((AgentGoldfishDeckCard entry, CardModel model) in deck.Zip(Models))
            {
                bool commander = commanderIds.Contains(entry.CardId);
                for (int copy = 0; copy < entry.Quantity; copy++)
                {
                    int index = nextIndex.GetValueOrDefault(entry.CardId);
                    nextIndex[entry.CardId] = index + 1;
                    var card = new Card(new AgentGoldfishCardCopy(entry.CardId, index), order++, model, commander);
                    (commander ? commanders : library).Add(card);
                }
            }

            Library = library.ToArray();
            Commanders = commanders.ToArray();
            Requirements = package.Cards.GroupBy(card => card.CardId)
                .Select(group => (group.Key, group.Sum(card => card.Quantity))).ToArray();
            PackageIds = Requirements.Select(requirement => requirement.Id).ToHashSet();
            int spellCount = library.Count(card => !card.Model.IsLand);
            double averageManaValue = spellCount == 0 ? 0
                : Math.Round((double)library.Where(card => !card.Model.IsLand).Sum(card => card.Model.ManaValue) / spellCount, 2);
            highCurveKeepProbability = LondonMulliganKeepRule.HighCurveKeepProbability(averageManaValue);
        }

        private readonly double highCurveKeepProbability;
        internal CardModel[] Models { get; }
        internal Card[] Library { get; }
        internal Card[] Commanders { get; }
        internal (Guid Id, int Quantity)[] Requirements { get; }
        internal HashSet<Guid> PackageIds { get; }

        /// <summary>Creates a fresh game state for the trial.</summary>
        internal TrialState Start(Random random)
        {
            Card[] order = (Card[])Library.Clone();
            var hand = new List<Card>(OpeningHandSize);
            int last = LondonMulliganKeepRule.LastDepth(isSingleton: true);
            for (int depth = 0; depth <= last; depth++)
            {
                Shuffle(order, random);
                hand.Clear();
                hand.AddRange(order.Take(OpeningHandSize));
                int lands = hand.Count(card => card.Model.IsLand);
                LondonMulliganKeepRule rule = LondonMulliganKeepRule.AtDepth(depth, isSingleton: true);
                bool hasRamp = rule.RampGate && lands == rule.LowLands
                    && hand.Any(card => !card.Model.IsLand && card.Model.Producer is not null);
                if (rule.Accepts(lands, hasRamp, highCurveKeepProbability, random) || depth == last)
                {
                    var library = order.Skip(OpeningHandSize).ToList();
                    BottomToKeep(hand, library, rule.Keep);
                    return new TrialState(this, library, hand, [], null, random, depth > 0);
                }
            }

            throw new InvalidOperationException("The London mulligan schedule must end with a forced keep.");
        }
    }

    /// <summary>Tracks cards, mana and package access during a single game.</summary>
    private sealed class TrialState
    {
        private readonly PreparedDeck deck;
        private readonly List<Card> library;
        private readonly List<Card> hand;
        private readonly List<(Card Card, int EntryTurn)> battlefield;
        private readonly List<Card> commandZone;
        private readonly Dictionary<Guid, int> commanderCasts;
        private readonly Random random;
        private readonly bool mulliganed;
        private int turn;
        private int? firstAssembledTurn;

        /// <summary>Initializes the trial with its own library and random stream.</summary>
        internal TrialState(
            PreparedDeck deck,
            List<Card> library,
            List<Card> hand,
            IEnumerable<Card> battlefield,
            IReadOnlyDictionary<Guid, int>? commanderCasts,
            Random random,
            bool mulliganed)
        {
            this.deck = deck;
            this.library = library;
            this.hand = hand;
            this.battlefield = battlefield.Select(card => (card, 0)).ToList();
            commandZone = deck.Commanders.Where(card => !this.battlefield.Any(entry => entry.Card == card)).ToList();
            this.commanderCasts = commanderCasts?.ToDictionary(entry => entry.Key, entry => entry.Value) ?? [];
            this.random = random;
            this.mulliganed = mulliganed;
        }

        /// <summary>Plays through the trial’s configured turn horizon.</summary>
        internal TrialResult Play(int maximumTurn)
        {
            var turns = new TrialTurn[maximumTurn];
            bool screw = false;
            int screwTurn = Math.Min(maximumTurn, LandScrewTurn);
            for (turn = 1; turn <= maximumTurn; turn++)
            {
                Draw(1);
                var pool = new AgentGoldfishManaPool();
                foreach ((Card card, int entryTurn) in battlefield)
                {
                    AddManaSource(pool, card, entryTurn);
                }

                PlayLand(pool);
                int startingMana = pool.Available;
                while (CastNext(ref pool))
                {
                }

                bool assembled = IsAssembled();
                bool castable = assembled && CanPayRemainingPackage(pool);
                turns[turn - 1] = new TrialTurn(assembled, castable, startingMana, pool.Available);
                if (turn == screwTurn)
                {
                    screw = LandCount() < screwTurn - LandScrewAllowance;
                }
            }

            bool flood = LandCount() + hand.Count(card => card.Model.IsLand) > maximumTurn + LandFloodAllowance;
            return new TrialResult(Array.AsReadOnly(turns), firstAssembledTurn, mulliganed, screw, flood);
        }

        /// <summary>Counts lands available for the current decision.</summary>
        private int LandCount() => battlefield.Count(entry => entry.Card.Model.IsLand);

        /// <summary>Selects and makes the turn’s land drop.</summary>
        private void PlayLand(AgentGoldfishManaPool pool)
        {
            ManaColor[] desiredColors = Candidates()
                .Where(spell => deck.PackageIds.Contains(spell.Card.Id))
                .FirstOrDefault(spell => !pool.TryPay(spell.Cost, spell.Card.Model.Pips, out _))
                .Card?.Model.Pips ?? [];
            Card? land = hand.Where(card => card.Model.IsLand)
                .Select(card => (Card: card, Tapped: LandEntersTapped(card)))
                .OrderBy(entry => entry.Tapped)
                .ThenByDescending(entry => !entry.Tapped
                    && entry.Card.Model.ManaOptions.Any(option => option.Any(color => desiredColors.Contains(color))))
                .ThenBy(entry => entry.Card.Order)
                .FirstOrDefault().Card;
            if (land is not null)
            {
                hand.Remove(land);
                EnterBattlefield(pool, land);
            }
        }

        /// <summary>Evaluates the modeled conditions for a tapped land entry.</summary>
        private bool LandEntersTapped(Card card)
        {
            if (card.Model.LandSource is not { } source)
            {
                return false;
            }

            // Match the castability simulator's count conditions using the lands already in play.
            return source.CountCondition switch
            {
                CountConditionKind.FastLand => LandCount() > source.CountThreshold,
                CountConditionKind.SlowLand => LandCount() < source.CountThreshold,
                CountConditionKind.EldThreshold => battlefield.Count(entry => entry.Card.Model.IsLand
                    && source.CountTypeFilter.Any(entry.Card.Model.HasLandSubtype)) < source.CountThreshold,
                _ => !source.EntersUntapped,
            };
        }

        /// <summary>Registers a permanent’s available mana production.</summary>
        private void AddManaSource(AgentGoldfishManaPool pool, Card card, int entryTurn)
        {
            if (entryTurn < turn || (!LandEntersTapped(card) && card.Model.Producer?.Kind != AgentGoldfishProducerKind.Dork))
            {
                pool.Add(card.Model.ManaOptions);
            }
        }

        /// <summary>Applies supported entry effects when a permanent resolves.</summary>
        private void EnterBattlefield(AgentGoldfishManaPool pool, Card card)
        {
            AddManaSource(pool, card, turn);
            battlefield.Add((card, turn));
            RecordAssembly();
        }

        /// <summary>Pairs a candidate spell with the information needed to cast it.</summary>
        private readonly record struct Spell(Card Card, bool FromCommandZone, int Cost);

        /// <summary>Enumerates spells available for the next casting decision.</summary>
        private IEnumerable<Spell> Candidates() => hand.Where(card => card.Model.IsCastableSpell)
            .Select(card => new Spell(card, false, card.Model.ManaValue))
            .Concat(commandZone.Where(card => card.Model.IsCastableSpell).Select(card =>
                new Spell(card, true, card.Model.ManaValue + CommanderTax * commanderCasts.GetValueOrDefault(card.Id))))
            .OrderBy(spell => spell.Cost)
            .ThenBy(spell => spell.Card.Order);

        /// <summary>Attempts the next spell in the pilot’s priority order.</summary>
        private bool CastNext(ref AgentGoldfishManaPool pool)
        {
            Spell[] candidates = Candidates()
                .Where(spell => spell.Card.Model.IsPermanent || !deck.PackageIds.Contains(spell.Card.Id))
                .Where(spell => spell.Card.Model.Tutors.Length == 0
                    || spell.Card.Model.Tutors.Any(tutor => FindTutorTarget(tutor) >= 0))
                .ToArray();
            var ordinary = candidates.Where(spell => spell.Card.Model.Ritual is null)
                .Select(spell => (Spell: spell, Priority: CastPriority(spell.Card)))
                .OrderBy(entry => entry.Priority)
                .ToArray();
            if (CastFirst(ordinary.Where(entry => entry.Priority < 4).Select(entry => entry.Spell), ref pool))
            {
                return true;
            }

            foreach (Spell ritual in candidates.Where(spell => spell.Card.Model.Ritual is { NetMana: > 0 }))
            {
                if (!pool.TryPay(ritual.Cost, ritual.Card.Model.Pips, out AgentGoldfishManaPool boosted))
                {
                    continue;
                }

                boosted.Add([ritual.Card.Model.Ritual!.Colors.ToArray()]);
                foreach (Spell piece in ordinary.Select(entry => entry.Spell)
                    .Where(spell => deck.PackageIds.Contains(spell.Card.Id))
                    .OrderBy(spell => spell.Cost).ThenBy(spell => spell.Card.Order))
                {
                    // The package pass already tried this same piece against the unboosted pool.
                    if (boosted.TryPay(piece.Cost, piece.Card.Model.Pips, out AgentGoldfishManaPool remainder))
                    {
                        Resolve(ritual, remainder);
                        Resolve(piece, remainder);
                        pool = remainder;
                        return true;
                    }
                }
            }

            return CastFirst(ordinary.Where(entry => entry.Priority == 4).Select(entry => entry.Spell), ref pool);
        }

        /// <summary>Ranks a spell for the pilot’s current plan.</summary>
        private int CastPriority(Card card)
        {
            if (card.Model.Producer is not null)
            {
                return 0;
            }

            if (card.Model.Draws)
            {
                return 1;
            }

            if (card.Model.Tutors.Length != 0)
            {
                return 2;
            }

            return deck.PackageIds.Contains(card.Id) ? 3 : 4;
        }

        /// <summary>Casts the first eligible spell from the ordered candidates.</summary>
        private bool CastFirst(IEnumerable<Spell> spells, ref AgentGoldfishManaPool pool)
        {
            foreach (Spell spell in spells)
            {
                if (pool.TryPay(spell.Cost, spell.Card.Model.Pips, out AgentGoldfishManaPool remainder))
                {
                    pool = remainder;
                    Resolve(spell, pool);
                    return true;
                }
            }

            return false;
        }

        /// <summary>Applies the supported effects of a successfully cast spell.</summary>
        private void Resolve(Spell spell, AgentGoldfishManaPool pool)
        {
            Card card = spell.Card;
            if (spell.FromCommandZone)
            {
                commandZone.Remove(card);
                commanderCasts[card.Id] = commanderCasts.GetValueOrDefault(card.Id) + 1;
            }
            else
            {
                hand.Remove(card);
            }

            if (card.Model.IsPermanent)
            {
                EnterBattlefield(pool, card);
            }

            foreach (AgentGoldfishEffect effect in card.Model.Effects)
            {
                switch (effect)
                {
                    case AgentGoldfishDraw draw:
                        Draw(draw.Count);
                        break;
                    case AgentGoldfishTutor tutor:
                        Tutor(pool, tutor);
                        break;
                }
            }
        }

        /// <summary>Transfers cards from the library into the trial hand.</summary>
        private void Draw(int requested)
        {
            int count = Math.Min(requested, library.Count);
            hand.AddRange(library.Take(count));
            library.RemoveRange(0, count);
            RecordAssembly();
        }

        /// <summary>Resolves a search using the tutor’s eligibility rules.</summary>
        private void Tutor(AgentGoldfishManaPool pool, AgentGoldfishTutor tutor)
        {
            int index = FindTutorTarget(tutor);
            if (index < 0)
            {
                return;
            }

            Card target = library[index];
            library.RemoveAt(index);
            if (tutor.Destination == AgentGoldfishTutorDestination.Battlefield)
            {
                EnterBattlefield(pool, target);
            }
            else
            {
                hand.Add(target);
                RecordAssembly();
            }

            Shuffle(library, random);
        }

        /// <summary>Chooses a library card satisfying the tutor’s constraints.</summary>
        private int FindTutorTarget(AgentGoldfishTutor tutor)
        {
            foreach ((Guid id, int quantity) in deck.Requirements)
            {
                if (CountInPlay(id) >= quantity)
                {
                    continue;
                }

                int index = library.FindIndex(card => card.Id == id && Matches(card.Model, tutor.Restriction));
                if (index >= 0)
                {
                    return index;
                }
            }

            return -1;
        }

        /// <summary>Checks a prospective search result against the required qualities.</summary>
        private static bool Matches(CardModel card, AgentGoldfishTutorRestriction restriction) => restriction switch
        {
            AgentGoldfishTutorRestriction.AnyCard => true,
            AgentGoldfishTutorRestriction.BasicLand => card.IsLand && card.HasType("Basic"),
            AgentGoldfishTutorRestriction.Land => card.IsLand,
            AgentGoldfishTutorRestriction.Creature => card.HasType("Creature"),
            AgentGoldfishTutorRestriction.Artifact => card.HasType("Artifact"),
            AgentGoldfishTutorRestriction.Enchantment => card.HasType("Enchantment"),
            AgentGoldfishTutorRestriction.Instant => card.HasType("Instant"),
            AgentGoldfishTutorRestriction.Sorcery => card.HasType("Sorcery"),
            AgentGoldfishTutorRestriction.InstantOrSorcery => card.HasType("Instant") || card.HasType("Sorcery"),
            _ => false
        };

        /// <summary>Counts relevant copies currently in play.</summary>
        private int CountInPlay(Guid id) => hand.Count(card => card.Id == id && !card.IsCommander)
            + CountOnBattlefield(id);

        /// <summary>Counts battlefield copies matching the specified card criteria.</summary>
        private int CountOnBattlefield(Guid id) => battlefield.Count(entry => entry.Card.Id == id);

        /// <summary>Checks whether all required package pieces are available.</summary>
        private bool IsAssembled() => deck.Requirements.All(piece => CountInPlay(piece.Id) >= piece.Quantity);

        /// <summary>Records the point when the package comes together.</summary>
        private void RecordAssembly()
        {
            if (firstAssembledTurn is null && IsAssembled())
            {
                firstAssembledTurn = turn;
            }
        }

        /// <summary>Tests whether available mana covers the outstanding package costs.</summary>
        private bool CanPayRemainingPackage(AgentGoldfishManaPool pool)
        {
            int total = 0;
            var pips = new List<ManaColor>();
            foreach ((Guid id, int quantity) in deck.Requirements)
            {
                int remaining = quantity - CountOnBattlefield(id);
                if (remaining <= 0)
                {
                    continue;
                }

                foreach (Card card in hand.Where(card => card.Id == id && !card.IsCommander).Take(remaining))
                {
                    // A land in hand still needs a land drop. An unknown cost cannot be priced.
                    if (card.Model.IsLand || !card.Model.HasManaCost)
                    {
                        return false;
                    }

                    total += card.Model.ManaValue;
                    pips.AddRange(card.Model.Pips);
                }
            }

            return pool.TryPay(total, pips, out _);
        }
    }
}
