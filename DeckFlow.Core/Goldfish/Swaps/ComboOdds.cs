using System.Collections;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish.Swaps;

/// <summary>Measures how often a deck sees all pieces of a combo.</summary>
public static class ComboOdds
{
    private static readonly int[] Checkpoints = [7, 10, 13, 16];

    /// <summary>Samples nested draws, counting commanders and optionally using known tutors.</summary>
    public static ComboOddsResult Measure(GoldfishDeck deck, IReadOnlyList<IReadOnlyList<string>> combos,
        IReadOnlyList<string> tutors, IReadOnlyDictionary<string, IReadOnlyList<string>> ownerTargets, int seed,
        int games = 100_000)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(games);
        var names = StringComparer.OrdinalIgnoreCase;
        var cards = deck.Library.Concat(deck.Commanders).ToArray();
        var byName = cards.ToLookup(card => card.Name, names);
        var overrides = ownerTargets.ToDictionary(pair => pair.Key, pair => pair.Value.ToHashSet(names), names);
        var searches = new Dictionary<string, Func<GoldfishCard, bool>>(names);
        var notCounted = new List<string>();
        foreach (string name in tutors.Distinct(names))
        {
            if (overrides.TryGetValue(name, out var targets))
            {
                searches.Add(name, piece => targets.Contains(piece.Name));
            }
            else if (byName[name].FirstOrDefault(card => card.ReadingStatus == GoldfishCardStatus.Full
                && !card.CastingCost.HasX && card.Search is not null)?.Search is { } search)
            {
                searches.Add(name, piece => CanFind(search, piece));
            }
            else
            {
                notCounted.Add(name);
            }
        }

        var samples = new List<ComboSample>();
        foreach (var combo in combos)
        {
            var pieces = combo.Distinct(names).ToArray();
            if (pieces.Length > 0 && pieces.All(byName.Contains))
            {
                samples.Add(new ComboSample(pieces, cards, byName, searches));
            }
        }

        var rows = new (int CardsSeen, double Natural, double WithTutors)[Checkpoints.Length];
        var natural = new int[rows.Length];
        var withTutors = new int[rows.Length];
        if (samples.Count > 0)
        {
            Sample(deck.Library.Count, cards.Length, samples.ToArray(), seed, games, natural, withTutors);
        }

        for (int row = 0; row < rows.Length; row++)
        {
            rows[row] = (Checkpoints[row], (double)natural[row] / games, (double)withTutors[row] / games);
        }

        return new(rows, searches.Keys.ToArray(), notCounted.AsReadOnly());
    }

    /// <summary>Tests whether the search effect can find the requested combo piece.</summary>
    private static bool CanFind(Tutor search, GoldfishCard piece)
    {
        if (search.Destination == Destination.Battlefield && !piece.IsLand && !piece.IsPermanent)
        {
            return false;
        }

        if (search.CardName is not null || search.BasicLand)
        {
            return StringComparer.OrdinalIgnoreCase.Equals(search.CardName, piece.Name)
                || (search.BasicLand && piece.IsBasicLand);
        }

        return (search.Types == CardType.None || (piece.Types & search.Types) != 0)
            && !(piece.ManaValue > search.MaximumManaValue);
    }

    /// <summary>Estimates access to the combo across sampled draws.</summary>
    private static void Sample(int librarySize, int cardCount, ComboSample[] combos, int seed, int games,
        int[] natural, int[] withTutors)
    {
        var random = new Random(seed);
        var positions = Enumerable.Range(0, librarySize).ToArray();
        var swaps = new int[Math.Min(librarySize, Checkpoints[^1])];
        for (int game = 0; game < games; game++)
        {
            foreach (var combo in combos)
            {
                combo.Reset(librarySize, cardCount);
            }

            int drawn = 0;
            bool complete = false;
            bool tutorable = false;
            for (int row = 0; row < Checkpoints.Length; row++)
            {
                int limit = Math.Min(Checkpoints[row], librarySize);
                for (; drawn < limit; drawn++)
                {
                    int other = random.Next(drawn, librarySize);
                    swaps[drawn] = other;
                    (positions[drawn], positions[other]) = (positions[other], positions[drawn]);
                    foreach (var combo in combos)
                    {
                        combo.See(positions[drawn]);
                    }
                }

                foreach (var combo in combos)
                {
                    complete |= combo.Complete;
                    tutorable |= complete || (!tutorable && combo.CanCompleteWithTutors());
                }

                natural[row] += complete ? 1 : 0;
                withTutors[row] += tutorable ? 1 : 0;
            }

            // Undo the same swaps in reverse so the next game starts from identity.
            for (int i = drawn - 1; i >= 0; i--)
            {
                int other = swaps[i];
                (positions[i], positions[other]) = (positions[other], positions[i]);
            }
        }
    }

    /// <summary>Tracks visible pieces and available tutors in one sample.</summary>
    private sealed class ComboSample
    {
        private readonly (int Piece, BitArray? Targets)[] positions;
        private readonly bool[] seen;
        private readonly BitArray[] available;
        private readonly int[] assigned;
        private readonly bool[] visited;
        private int missing;
        private int tutorCount;

        /// <summary>Prepares the slot and tutor mappings for the combo.</summary>
        public ComboSample(string[] pieces, GoldfishCard[] cards, ILookup<string, GoldfishCard> byName,
            Dictionary<string, Func<GoldfishCard, bool>> searches)
        {
            var names = StringComparer.OrdinalIgnoreCase;
            var indexes = pieces.Select((name, index) => (name, index))
                .ToDictionary(piece => piece.name, piece => piece.index, names);
            var masks = new Dictionary<string, BitArray>(names);
            foreach (var (name, finds) in searches)
            {
                if (!indexes.ContainsKey(name))
                {
                    masks.Add(name, new BitArray(pieces.Select(piece => byName[piece].Any(finds)).ToArray()));
                }
            }

            positions = cards.Select(card => (indexes.GetValueOrDefault(card.Name, -1),
                masks.GetValueOrDefault(card.Name))).ToArray();
            seen = new bool[pieces.Length];
            available = new BitArray[cards.Length];
            assigned = new int[pieces.Length];
            visited = new bool[pieces.Length];
        }

        public bool Complete => missing == 0;

        /// <summary>Clears the previous draw before a new sample.</summary>
        public void Reset(int librarySize, int cardCount)
        {
            Array.Clear(seen);
            missing = seen.Length;
            tutorCount = 0;
            for (int i = librarySize; i < cardCount; i++)
            {
                See(i);
            }
        }

        /// <summary>Records the card revealed at this slot.</summary>
        public void See(int position)
        {
            var (piece, targets) = positions[position];
            if (piece >= 0 && !seen[piece])
            {
                seen[piece] = true;
                missing--;
            }

            if (targets is not null)
            {
                available[tutorCount++] = targets;
            }
        }

        /// <summary>Checks whether distinct tutors can cover every missing piece.</summary>
        public bool CanCompleteWithTutors()
        {
            if (tutorCount < missing)
            {
                return false;
            }

            Array.Fill(assigned, -1);
            int matched = 0;
            for (int tutor = 0; tutor < tutorCount; tutor++)
            {
                Array.Clear(visited);
                if (TryAssign(tutor) && ++matched == missing)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Attempts to match one missing piece to an unused eligible tutor.</summary>
        private bool TryAssign(int tutor)
        {
            for (int piece = 0; piece < seen.Length; piece++)
            {
                if (seen[piece] || visited[piece] || !available[tutor][piece])
                {
                    continue;
                }

                visited[piece] = true;
                if (assigned[piece] < 0 || TryAssign(assigned[piece]))
                {
                    assigned[piece] = tutor;
                    return true;
                }
            }

            return false;
        }
    }
}
