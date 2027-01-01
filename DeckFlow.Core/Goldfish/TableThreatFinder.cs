namespace DeckFlow.Core.Goldfish;

/// <summary>Discovers candidate threats from card observations and winner data.</summary>
internal sealed partial class TableThreatFinder
{
    /// <summary>Represents a candidate card and its associated table outcome statistics.</summary>
    internal sealed record Threat(int Seat, int Owner, string CardName, double EarlyWinRate,
        double OtherWinRate, double Cost, double StandardError, int EarlyGames, int OtherGames)
    {
        internal bool Simplified { get; init; }
    }

    private readonly GoldfishDeck[] _decks;
    private readonly bool[][] _eligible;
    private readonly bool _enableRepeatableUntapFinish;

    /// <summary>Initializes the deck and card indexes used for discovery and confirmation.</summary>
    internal TableThreatFinder(IReadOnlyList<GoldfishDeck> decks, bool enableRepeatableUntapFinish = false)
    {
        if (decks.Count != TableSimulator.SeatCount)
        {
            throw new ArgumentException("Threat analysis requires four decks.", nameof(decks));
        }

        _decks = decks.ToArray();
        _enableRepeatableUntapFinish = enableRepeatableUntapFinish;
        _eligible = new bool[_decks.Length][];
        var exclusions = new TableThreatExclusions[_decks.Length];
        for (int seat = 0; seat < _decks.Length; seat++)
        {
            (_eligible[seat], exclusions[seat]) = Classify(_decks[seat]);
        }

        Exclusions = Array.AsReadOnly(exclusions);
    }

    internal IReadOnlyList<TableThreatExclusions> Exclusions { get; }

    /// <summary>Runs and records the baseline games used for threat discovery.</summary>
    internal TableRecordedGames Record(int seed, CancellationToken cancellationToken, int gameCount = TableThreatSettings.DefaultDiscoveryGames,
        int? workers = null, int firstGame = TableThreatSettings.DefaultDiscoveryFirstGame) =>
        TableRecordedGames.Record(_decks, _eligible, seed, firstGame, gameCount,
            workers ?? TableThreatSettings.DefaultWorkers, _enableRepeatableUntapFinish, cancellationToken);

    /// <summary>Finds candidates from recorded outcomes, optionally using shuffled winners as a control.</summary>
    internal Threat[] Find(TableRecordedGames games, CancellationToken cancellationToken, int? shuffleSeed = null)
    {
        byte[] winners = games.Winners(cancellationToken);
        if (shuffleSeed is int seed)
        {
            new Random(seed).Shuffle(winners);
        }

        return Find(games, winners, cancellationToken);
    }

    /// <summary>Finds candidates from recorded outcomes, optionally using shuffled winners as a control.</summary>
    private Threat[] Find(TableRecordedGames games, byte[] winners, CancellationToken cancellationToken)
    {
        int[] wins = new int[TableSimulator.SeatCount + 1];
        foreach (byte winner in winners)
        {
            wins[winner]++;
        }

        int[][][] early = _eligible.Select(cards => cards.Select(_ => new int[wins.Length]).ToArray()).ToArray();
        games.CountEarly(winners, early, cancellationToken);
        var threats = new List<Threat>();
        for (int seat = 0; seat < _decks.Length; seat++)
        {
            var candidates = new List<Threat>();
            for (int owner = 0; owner < _decks.Length; owner++)
            {
                if (owner != seat)
                {
                    FindAgainst(seat, owner, wins[seat + 1], games.Count, early[owner], candidates);
                }
            }

            threats.AddRange(candidates.OrderByDescending(card => card.Cost).ThenBy(card => card.Owner)
                .ThenBy(card => card.CardName, StringComparer.Ordinal).Take(3));
        }

        return threats.ToArray();
    }

    /// <summary>Finds cards from one rival that correlate with the current seat's loss rate.</summary>
    private void FindAgainst(int seat, int owner, int totalWins, int totalGames, int[][] early,
        List<Threat> candidates)
    {
        for (int id = 0; id < early.Length; id++)
        {
            int earlyGames = early[id].Sum();
            int otherGames = totalGames - earlyGames;
            if (earlyGames == 0 || otherGames == 0)
            {
                continue;
            }

            int earlyWins = early[id][seat + 1];
            int otherWins = totalWins - earlyWins;
            long winDifference = (long)otherWins * earlyGames - (long)earlyWins * otherGames;
            long groupProduct = (long)earlyGames * otherGames;
            // Why: Compare two percentage points exactly, including at the cutoff.
            if (winDifference < (groupProduct + 49) / 50)
            {
                continue;
            }

            double earlyRate = (double)earlyWins / earlyGames;
            double otherRate = (double)otherWins / otherGames;
            double cost = (double)winDifference / groupProduct;
            double error = Math.Sqrt(earlyRate * (1 - earlyRate) / earlyGames
                + otherRate * (1 - otherRate) / otherGames);
            if (cost >= 4 * error)
            {
                var card = _decks[owner].Facts.Cards[id];
                candidates.Add(new Threat(seat, owner, card.Name, earlyRate,
                    otherRate, cost, error, earlyGames, otherGames)
                { Simplified = card.HasApproximateReading });
            }
        }
    }

    /// <summary>Builds the deck's eligible card set and records reasons for exclusions.</summary>
    private static (bool[] Eligible, TableThreatExclusions Exclusions) Classify(GoldfishDeck deck)
    {
        IReadOnlyList<GoldfishCard> cards = deck.Facts.Cards;
        var eligible = new bool[cards.Count];
        int repeated = 0, unread = 0, commander = 0;
        foreach (var copies in cards.Select((card, id) => (Card: card, Id: id))
            .GroupBy(copy => copy.Card.Name, StringComparer.OrdinalIgnoreCase))
        {
            var first = copies.First();
            if (copies.All(copy => copy.Card.IsLand))
            {
                continue;
            }

            if (copies.Skip(1).Any())
            {
                repeated++;
            }
            else if (first.Id < deck.Commanders.Count)
            {
                commander++;
            }
            else if (first.Card.ReadingStatus is not (GoldfishCardStatus.Full or GoldfishCardStatus.Partial))
            {
                unread++;
            }
            else
            {
                eligible[first.Id] = true;
            }
        }

        return (eligible, new TableThreatExclusions(Unread: unread, Repeated: repeated, Commander: commander));
    }
}
