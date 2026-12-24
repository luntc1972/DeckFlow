using System.Numerics;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed class GoldfishSearch(GoldfishPlayer _player, GoldfishPolicy _policy, GoldfishCombos _combos)
{
    private GoldfishGame Game => _player.Game;

    internal void Resolve(GoldfishCard spell)
    {
        if (Game.Finished)
        {
            return;
        }

        if (spell.Search is { } tutor)
        {
            int index = BestTutorTarget(tutor);
            if (index >= 0)
            {
                int id = _player.Library[index];
                _player.SetAside(index);
                _player.Shuffle();
                PutTutorTarget(id, tutor);
            }
            else
            {
                _player.Shuffle();
            }

            return;
        }

        int count = spell.LandsToBattlefield + spell.LandsToHand;
        if (count == 0)
        {
            return;
        }

        Span<int> chosen = stackalloc int[_player.Library.Length];
        ManaColor colors = _policy.LandColors();
        int found = 0;
        while (found < count)
        {
            int index = BestLand(spell, colors);
            if (index < 0)
            {
                break;
            }

            int id = _player.Library[index];
            _player.SetAside(index);
            chosen[found++] = id;
            colors |= _player.Card(id).LandMana.Colors;
        }

        _player.Shuffle();
        for (int i = 0; i < found && !Game.Finished; i++)
        {
            int id = chosen[i];
            if (i < spell.LandsToBattlefield)
            {
                _player.EnterLand(id, spell.SearchedLandsEnterTapped || !_player.Card(id).EntersUntapped);
            }
            else
            {
                _player.Hand.Add(id);
            }
        }
    }

    private int BestLand(GoldfishCard spell, ManaColor colors)
    {
        int bestIndex = -1;
        int bestId = -1;
        int bestScore = -1;
        ReadOnlySpan<int> library = _player.Library;
        for (int i = 0; i < library.Length; i++)
        {
            int id = library[i];
            GoldfishCard land = _player.Card(id);
            if (!land.IsLand || (spell.SearchesBasicLandsOnly && !land.IsBasicLand)
                || (spell.SearchedLandTypes != ManaColor.None && (land.LandTypes & spell.SearchedLandTypes) == 0))
            {
                continue;
            }

            int score = (land.IsBasicLand ? 64 : 0) + BitOperations.PopCount((uint)(land.LandMana.Colors & ~colors));
            if (score > bestScore || (score == bestScore && _policy.Compare(id, bestId) < 0))
            {
                bestIndex = i;
                bestId = id;
                bestScore = score;
            }
        }

        return bestIndex;
    }

    private int BestTutorTarget(Tutor tutor)
    {
        ReadOnlySpan<int> library = _player.Library;
        int bestIndex = -1;
        int bestId = -1;
        int bestMissing = int.MaxValue;
        int bestThreat = int.MinValue;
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
            if (missing < bestMissing || (missing == bestMissing
                && (threat > bestThreat || (threat == bestThreat && _policy.Compare(id, bestId) < 0))))
            {
                bestIndex = i;
                bestId = id;
                bestMissing = missing;
                bestThreat = threat;
            }
        }

        return bestIndex;
    }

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
                    _player.EnterLand(id, tutor.EntersTapped || !card.EntersUntapped);
                }
                else
                {
                    _player.Resolve(id, tutor.EntersTapped);
                }

                break;
        }
    }
}
