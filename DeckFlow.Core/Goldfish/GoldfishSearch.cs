using System.Numerics;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>Resolves supported library searches and the destination of each result.</summary>
internal sealed class GoldfishSearch(GoldfishPlayer _player, GoldfishPolicy _policy, GoldfishCombos _combos)
{
    private IGoldfishDriver Driver => _player.Driver;

    // Only entries placed by an effect that defers its entry triggers take this path.
    // Capture the printed search and its charge now, but choose from the library on resolution.
    internal sealed record EntryTrigger(GoldfishCard Card, int Charge, bool Free)
    {
        internal void Resolve(GoldfishPlayer controller) =>
            controller.Policy.Search.Resolve(Card, charge: Charge, free: Free);
    }

    internal static bool HasEntrySearch(GoldfishCard card, int charge, bool free) =>
        card.Search is { } tutor ? GoldfishEffects.Matches(tutor.Trigger, Trigger.Resolution) && tutor.MinimumCharge <= charge
            : (!free || !card.SearchesXLands) && card.LandsToBattlefield + card.LandsToHand > 0;

    /// <summary>Dispatches the search according to its target requirements.</summary>
    internal void Resolve(GoldfishCard spell, Trigger trigger = Trigger.Resolution, int charge = 0, bool free = false)
    {
        if (Driver.Finished)
        {
            return;
        }

        if (spell.Search is { } tutor)
        {
            if (!GoldfishEffects.Matches(tutor.Trigger, trigger) || tutor.MinimumCharge > charge)
            {
                return;
            }

            var search = _player.CaptureLibrarySearch();
            int index = tutor.BasicLand || tutor.CardName is not null ? BasicOrNamed(tutor) : BestTutorTarget(tutor, resolve: true);
            int id = index >= 0 ? _player.Library[index] : -1;
            if (index >= 0)
            {
                _player.SetAside(index);
            }
            _player.Shuffle();
            if (index >= 0)
            {
                PutTutorTarget(id, tutor);
            }
            search?.Resolve();
            return;
        }

        if (trigger != Trigger.Resolution || (free && spell.SearchesXLands))
        {
            return;
        }

        int count = spell.LandsToBattlefield + spell.LandsToHand;
        if (count == 0)
        {
            return;
        }

        var landSearch = _player.CaptureLibrarySearch();
        Span<int> chosen = stackalloc int[_player.Library.Length];
        ManaColor colors = _policy.LandColors();
        int found = 0;
        while (found < count)
        {
            int index = BestLand(colors, spell.SearchesBasicLandsOnly, spell.SearchedLandTypes);
            if (index < 0)
            {
                break;
            }

            int id = _player.Library[index];
            _player.SetAside(index);
            chosen[found++] = id;
            colors |= _player.Card(id).ExpectedLandMana.Colors;
        }

        _player.Shuffle();
        for (int i = 0; i < found && !Driver.Finished; i++)
        {
            int id = chosen[i];
            if (i < spell.LandsToBattlefield)
            {
                _player.EnterLand(id, spell.SearchedLandsEnterTapped);
            }
            else
            {
                _player.Hand.Add(id);
            }
        }
        landSearch?.Resolve();
    }

    /// <summary>Checks whether a land qualifies by basic type or a named subtype.</summary>
    private int BasicOrNamed(Tutor tutor)
    {
        int bestBasic = tutor.BasicLand ? BestLand(_policy.LandColors(), basicsOnly: true) : -1;
        if (tutor.CardName is not { } name)
        {
            return bestBasic;
        }

        int lands = 0;
        foreach (var permanent in _player.Board)
        {
            if (permanent.Land)
            {
                lands++;
            }

            if (tutor.BasicLand && permanent.Card.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return bestBasic;
            }
        }

        bool hasLand = false;
        foreach (int id in _player.Hand)
        {
            GoldfishCard card = _player.Card(id);
            if (tutor.BasicLand && card.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return bestBasic;
            }

            hasLand |= card.HasLandFace || card.IsLand;
        }

        if (bestBasic >= 0 && lands < 5 && !hasLand)
        {
            return bestBasic;
        }

        ReadOnlySpan<int> library = _player.Library;
        for (int i = library.Length - 1; i >= 0; i--)
        {
            GoldfishCard target = _player.Card(library[i]);
            if (target.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                && (tutor.Destination != Destination.Battlefield || target.IsLand || target.IsPermanent))
            {
                return i;
            }
        }

        return bestBasic;
    }

    /// <summary>Chooses an eligible land for the current mana needs.</summary>
    private int BestLand(ManaColor colors, bool basicsOnly, ManaColor types = ManaColor.None)
    {
        int bestIndex = -1;
        int bestId = -1;
        int bestScore = -1;
        ReadOnlySpan<int> library = _player.Library;
        for (int i = 0; i < library.Length; i++)
        {
            int id = library[i];
            GoldfishCard land = _player.Card(id);
            if (!land.IsLand || (basicsOnly && !land.IsBasicLand)
                || (types != ManaColor.None && (land.LandTypes & types) == 0))
            {
                continue;
            }

            int score = (land.IsBasicLand ? 64 : 0) + BitOperations.PopCount((uint)(land.ExpectedLandMana.Colors & ~colors));
            if (score > bestScore || (score == bestScore && _policy.Compare(id, bestId) < 0))
            {
                bestIndex = i;
                bestId = id;
                bestScore = score;
            }
        }

        return bestIndex;
    }

    /// <summary>Locates a Spacecraft meeting the search conditions.</summary>
    internal int FindSpacecraft() => BestTutorTarget(new Tutor(CardType.Spacecraft, null, Destination.Battlefield));

    /// <summary>Puts the selected Spacecraft into play with its charge counters.</summary>
    internal void PutChargedSpacecraft(int index, int charge)
    {
        var search = _player.CaptureLibrarySearch();
        int id = _player.Library[index];
        _player.SetAside(index);
        _player.Resolve(id, charge: charge);
        _player.Shuffle();
        search?.Resolve();
    }

    /// <summary>Finds an eligible artifact for the upgrade effect.</summary>
    internal int? FindArtifactUpgrade(double minimum)
    {
        int index = BestTutorTarget(new Tutor(CardType.Artifact, null, Destination.Battlefield),
            resolve: true, artifactUpgradeFrom: minimum);
        return index >= 0 ? _player.Library[index] : null;
    }

    /// <summary>Moves the chosen artifact upgrade to its destination.</summary>
    internal void PutArtifactUpgrade(int id)
    {
        var search = _player.CaptureLibrarySearch();
        // Death triggers may move the chosen card or shift its library position.
        int index = _player.Library.IndexOf(id);
        if (index >= 0)
        {
            _player.SetAside(index);
        }

        _player.Shuffle();
        if (index >= 0)
        {
            _player.Resolve(id, free: true);
        }
        search?.Resolve();
    }

    /// <summary>Ranks eligible library cards for the current tutor.</summary>
    private int BestTutorTarget(Tutor tutor, bool resolve = false, double? artifactUpgradeFrom = null)
    {
        ReadOnlySpan<int> library = _player.Library;
        int bestIndex = -1;
        int bestId = -1;
        int bestMissing = int.MaxValue;
        int bestThreat = int.MinValue;
        double bestManaValue = 0;
        Dictionary<string, int>? choices = resolve && _policy.Situation is not null ? new(StringComparer.OrdinalIgnoreCase) : null;
        for (int i = 0; i < library.Length; i++)
        {
            int id = library[i];
            GoldfishCard card = _player.Card(id);
            if ((tutor.Types != CardType.None && (card.Types & tutor.Types) == 0)
                || card.ManaValue > tutor.MaximumManaValue
                || (tutor.Destination == Destination.Battlefield && !card.IsLand && !card.IsPermanent))
            {
                continue;
            }

            int missing = _combos.MissingFor(card.Name);
            int threat = GoldfishPolicy.Threat(card);
            bool prefers = missing < bestMissing || (missing == bestMissing
                && (threat > bestThreat || (threat == bestThreat && _policy.Compare(id, bestId) < 0)));
            if (artifactUpgradeFrom is double minimum)
            {
                // Combo pieces count by name even when their rules text is unread.
                if (card.ManaValue <= minimum || (card.Types & CardType.Creature) != 0 || card.IsLand
                    || (!card.IsModelled && missing == int.MaxValue))
                {
                    continue;
                }

                if (missing == bestMissing && card.ManaValue != bestManaValue)
                {
                    prefers = card.ManaValue > bestManaValue;
                }

                if (prefers)
                {
                    bestManaValue = card.ManaValue;
                }
            }

            if (choices is not null && (!choices.TryGetValue(card.Name, out int copy)
                || _policy.Compare(id, library[copy]) < 0))
            {
                choices[card.Name] = i;
            }

            if (prefers)
            {
                bestIndex = i;
                bestId = id;
                bestMissing = missing;
                bestThreat = threat;
            }
        }

        if (choices is not { Count: > 1 })
        {
            return bestIndex;
        }

        choices[_player.Card(bestId).Name] = bestIndex;
        var options = new List<GoldfishOption>(choices.Count);
        var positions = new Dictionary<int, int>(choices.Count);
        foreach (var (name, position) in choices)
        {
            int id = library[position];
            options.Add(new GoldfishOption(id, name));
            positions.Add(id, position);
        }

        return positions[_policy.Choose(GoldfishDecisionKind.Tutor, GoldfishCastingPass.None, bestId, options)];
    }

    /// <summary>Moves the chosen tutor result out of the library.</summary>
    private void PutTutorTarget(int id, Tutor tutor)
    {
        GoldfishCard card = _player.Card(id);
        switch (tutor.Destination)
        {
            case Destination.Hand:
                _player.Hand.Add(id);
                break;
            case Destination.LibraryTop:
                _player.PutOnTop(id);
                break;
            case Destination.Battlefield:
                if (card.IsLand)
                {
                    _player.EnterLand(id, tutor.EntersTapped);
                }
                else
                {
                    _player.Resolve(id, tutor.EntersTapped);
                }

                break;
        }
    }
}
