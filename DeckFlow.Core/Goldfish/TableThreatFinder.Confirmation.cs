namespace DeckFlow.Core.Goldfish;

/// <summary>Runs paired counterfactual trials to confirm candidate threats.</summary>
internal sealed partial class TableThreatFinder
{
    /// <summary>Discovers candidates and confirms their effects with paired table replays.</summary>
    internal IReadOnlyList<TableThreatSeat> Analyze(int seed, TableThreatSettings settings, CancellationToken token) =>
        Analyze(seed, settings, token, Record, RecordPairs);

    /// <summary>Discovers candidates and confirms their effects with paired table replays.</summary>
    internal IReadOnlyList<TableThreatSeat> Analyze(int seed, TableThreatSettings settings, CancellationToken token,
        Func<int, CancellationToken, int, int?, int, TableRecordedGames> record,
        Func<Threat, int, int, TableThreatSettings, CancellationToken, TableThreatPairs> recordPairs)
    {
        var games = record(seed, token, settings.DiscoveryGames, settings.Workers, settings.DiscoveryFirstGame);
        byte[] winners = games.Winners(token);
        Threat[] flagged = Find(games, winners, token);
        var confirmed = _decks.Select(_ => new List<TableConfirmedThreat>()).ToArray();
        var dropped = new int[_decks.Length];
        var insufficient = new int[_decks.Length];

        for (int index = 0; index < flagged.Length; index++)
        {
            Threat threat = flagged[index];
            int first = settings.ConfirmationFirstGame + index * settings.ConfirmationRange;
            var pairs = recordPairs(threat, seed, first, settings, token);
            if (pairs.Count < settings.ConfirmationPairs)
            {
                insufficient[threat.Seat]++;
            }
            else if (Confirm(threat, pairs, token) is { } result)
            {
                confirmed[threat.Seat].Add(result);
            }
            else
            {
                dropped[threat.Seat]++;
            }
        }

        return Array.AsReadOnly(_decks.Select((_, seat) =>
        {
            double winRate = (double)winners.Count(winner => winner == seat + 1) / games.Count;
            return new TableThreatSeat(winRate, confirmed[seat].AsReadOnly(), dropped[seat], insufficient[seat],
                Exclusions[seat]);
        }).ToArray());
    }

    /// <summary>Records the outcomes for a threat's present and absent replay pairs.</summary>
    internal TableThreatPairs RecordPairs(Threat threat, int seed, int first, TableThreatSettings settings,
        CancellationToken token)
    {
        const int batchSize = 4096;
        var pairs = new TableThreatPairs();
        for (int tried = 0; tried < settings.ConfirmationRange && pairs.Count < settings.ConfirmationPairs;)
        {
            int needed = settings.ConfirmationPairs - pairs.Count;
            int batch = Math.Min(batchSize, Math.Min(needed, settings.ConfirmationRange - tried));
            byte[][] chunks = TableGameRunner.Run(first + tried, batch,
                settings.Workers ?? TableThreatSettings.DefaultWorkers, token,
                (start, count, cancellation) => PlayPairs(threat, seed, start, count, cancellation));
            foreach (byte[] chunk in chunks)
            {
                pairs.Add(chunk);
            }

            tried += batch;
        }

        return pairs;
    }

    /// <summary>Runs two standardized scenarios per sample to compare the threat's presence.</summary>
    private byte[] PlayPairs(Threat threat, int seed, int first, int count, CancellationToken token)
    {
        var rows = new byte[count * TableThreatPairs.RowSize];
        var placement = new TableGame.Placement(threat.Owner, threat.CardName, true);
        var latePlacement = placement with { Present = false };
        int offset = 0;
        int nextCard = 0;

        // Records one card's observation or outcome for paired threat confirmation.
        void RecordCard(TableGame.Seat seat, int id)
        {
            if (seat.Position == threat.Seat && _eligible[seat.Position][id])
            {
                rows[nextCard++] = (byte)id;
            }
        }

        for (int number = first; number < first + count; number++)
        {
            nextCard = offset + 1;
            var present = new TableGame(_decks, seed, number, placement: placement, enableRepeatableUntapFinish: _enableRepeatableUntapFinish);
            present.Run(token, recordEarly: RecordCard);
            if (!present.Usable)
            {
                continue;
            }

            var absent = new TableGame(_decks, seed, number, placement: latePlacement, enableRepeatableUntapFinish: _enableRepeatableUntapFinish);
            absent.Run(token);
            rows[offset] = TableThreatPairs.Encode(present.Winner?.Position, absent.Winner?.Position);
            offset += TableThreatPairs.RowSize;
        }

        return rows[..offset];
    }

    /// <summary>Tests whether removing a candidate changes outcomes enough to report a confirmed threat.</summary>
    internal TableConfirmedThreat? Confirm(Threat threat, TableThreatPairs pairs, CancellationToken token,
        int? shuffleSeed = null)
    {
        if (pairs.Count < 2)
        {
            return null;
        }

        var (total, early) = CountPairs(threat.Seat, pairs, token, shuffleSeed);
        double loss = -total.Change;
        if (loss < 0.02 || loss < 3 * total.StandardError)
        {
            return null;
        }

        return new TableConfirmedThreat(threat.CardName, threat.Owner + 1, loss, GoldfishStatistics.Normal95Multiplier * total.StandardError,
            total.PresentWinRate, total.AbsentWinRate, total.Count, OwnCards(threat.Seat, total, early))
        {
            Simplified = threat.Simplified,
        };
    }

    /// <summary>Counts paired outcomes overall and for the requested early-card slices.</summary>
    internal (TableThreatPairs.Sample Total, TableThreatPairs.Sample[] Early) CountPairs(
        int seat, TableThreatPairs pairs, CancellationToken token, int? shuffleSeed)
    {
        var total = new TableThreatPairs.Sample();
        var early = new TableThreatPairs.Sample[_eligible[seat].Length];
        pairs.CountOutcomes(seat, early, ref total, token, shuffleSeed);
        return (total, early);
    }

    /// <summary>Summarizes the seat's own cards observed in confirmed threat scenarios.</summary>
    internal IReadOnlyList<TableThreatOwnCard> OwnCards(int seat, TableThreatPairs.Sample total,
        TableThreatPairs.Sample[] early)
    {
        var ownCards = new List<TableThreatOwnCard>();
        for (int id = 0; id < early.Length; id++)
        {
            var other = total.Minus(early[id]);
            if (early[id].Count < 2 || other.Count < 2)
            {
                continue;
            }

            double difference = early[id].Change - other.Change;
            double error = Math.Sqrt(early[id].VarianceOfMean + other.VarianceOfMean);
            if (difference != 0 && Math.Abs(difference) >= 4 * error)
            {
                var card = _decks[seat].Facts.Cards[id];
                ownCards.Add(new TableThreatOwnCard(card.Name, difference, GoldfishStatistics.Normal95Multiplier * error,
                    early[id].PresentWinRate, other.PresentWinRate)
                { Simplified = card.HasApproximateReading });
            }
        }

        return ownCards.AsReadOnly();
    }
}
