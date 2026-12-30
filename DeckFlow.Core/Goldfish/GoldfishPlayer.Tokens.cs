using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal sealed partial class GoldfishPlayer
{
    private sealed record TokenUse(Cost Cost, int ResultAmount, int Limit = int.MaxValue);

    private static readonly TokenUse[] TokenUses =
    [
        new(new Cost { Generic = 2 }, ResultAmount: 1, Limit: 5),
        new(new Cost { Generic = 2 }, ResultAmount: 3),
        new(new Cost { Generic = 1 }, ResultAmount: 1),
    ];

    private static readonly GoldfishCard[] ArtifactTokens = Enum.GetValues<GoldfishTokenType>()
        .Select(type => new GoldfishCard { Name = $"{type} token", IsPermanent = true, Types = CardType.Artifact })
        .ToArray();

    private readonly int[] _tokens = new int[(int)GoldfishTokenType.Treasure + 1];
    private readonly bool _trackArtifactTokens;

    internal int TokenCount(GoldfishTokenType type) => _trackArtifactTokens
        ? Board.Count(permanent => CanSpendToken(permanent, type))
        : _tokens[(int)type];

    internal void SetTokenCount(GoldfishTokenType type, int amount)
    {
        if (!_trackArtifactTokens)
        {
            _tokens[(int)type] = amount;
            return;
        }

        int change = amount - TokenCount(type);
        if (change > 0)
        {
            AddTrackedTokens(type, change);
            return;
        }

        // Spend newly made resources first so older artifacts remain available for combat.
        for (int index = Board.Count - 1; index >= 0 && change < 0; index--)
        {
            Permanent token = Board[index];
            if (!CanSpendToken(token, type))
            {
                continue;
            }

            if (BatchDeaths && token.Creature)
            {
                QueueCreatureDeaths([token]);
            }

            RemoveFromBoard(token);
            change++;
        }
    }

    private bool CanSpendToken(Permanent permanent, GoldfishTokenType type) =>
        permanent.ResourceToken == type && (type == GoldfishTokenType.Clue || (!permanent.Tapped && Ready(permanent)));

    private void AddTrackedTokens(GoldfishTokenType type, int count)
    {
        GoldfishCard card = ArtifactTokens[(int)type];
        for (int index = 0; index < count; index++)
        {
            Board.Add(new Permanent(card, -1, Driver.Turn, false, false, 0, Driver.OwnTurns) { ResourceToken = type });
        }
    }

    internal int Clues
    {
        get => TokenCount(GoldfishTokenType.Clue);
        set => SetTokenCount(GoldfishTokenType.Clue, value);
    }

    internal void MakeTokens(GoldfishTokenType type, int count)
    {
        if (_trackArtifactTokens)
        {
            AddTrackedTokens(type, count);
        }
        else
        {
            _tokens[(int)type] += count;
        }

        bool queued = QueueTokenEvents(Trigger.TokenMade, type, count);
        if (_hasAnyTokenEvents)
        {
            for (int i = 0; i < count && _triggers?.HasRoom == true; i++)
            {
                QueueTrigger(Trigger.AnyTokenMade);
            }
        }

        if (queued || _hasAnyTokenEvents)
        {
            ResolveTriggers();
        }
    }

    internal void TreasurePaymentCommitted(int count) =>
        QueueTokenEvents(Trigger.TokenSacrificed, GoldfishTokenType.Treasure, count);

    internal void UseClues() => UseTokens(GoldfishTokenType.Clue);

    internal void UseTokens(GoldfishTokenType type)
    {
        TokenUse use = TokenUses[(int)type];
        for (int used = 0; used < use.Limit && TokenCount(type) > 0 && !Driver.Finished && _triggers?.HasRoom != false; used++)
        {
            if (((type is GoldfishTokenType.Clue or GoldfishTokenType.Blood) && TopCard < 0)
                || (type == GoldfishTokenType.Blood && Hand.Count == 0)
                || !Mana.Pay(use.Cost, reserve: type == GoldfishTokenType.Food ? Policy.TableReserve() : null))
            {
                break;
            }

            SetTokenCount(type, TokenCount(type) - 1);
            if (type == GoldfishTokenType.Clue)
            {
                QueueTrigger(Trigger.ClueSacrificed, tokenType: type);
                ResolveTriggers();
            }
            else
            {
                QueueTokenEvents(Trigger.TokenSacrificed, type, 1);
            }

            if (Driver.Finished)
            {
                break;
            }

            switch (type)
            {
                case GoldfishTokenType.Clue:
                    Draw(use.ResultAmount);
                    break;
                case GoldfishTokenType.Food:
                    GainLife(use.ResultAmount);
                    break;
                case GoldfishTokenType.Blood:
                    Policy.Discard();
                    Draw(use.ResultAmount);
                    break;
            }

            if (type != GoldfishTokenType.Clue)
            {
                ResolveTriggers();
            }
        }
    }

    private bool QueueTokenEvents(Trigger trigger, GoldfishTokenType type, int count)
    {
        if (!_hasTokenEvents || count == 0)
        {
            return false;
        }

        for (int i = 0; i < count && _triggers?.HasRoom == true; i++)
        {
            QueueTrigger(trigger, tokenType: type);
        }

        return true;
    }
}
