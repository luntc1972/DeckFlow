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
        new(new Cost(), ResultAmount: 1),
    ];

    private readonly int[] _tokens = new int[TokenUses.Length];

    internal int TokenCount(GoldfishTokenType type) => _tokens[(int)type];

    internal void SetTokenCount(GoldfishTokenType type, int amount) => _tokens[(int)type] = amount;

    internal int TreasureMana => TokenCount(GoldfishTokenType.Treasure) * TokenUses[(int)GoldfishTokenType.Treasure].ResultAmount;

    internal int Clues
    {
        get => TokenCount(GoldfishTokenType.Clue);
        set => SetTokenCount(GoldfishTokenType.Clue, value);
    }

    internal void MakeTokens(GoldfishTokenType type, int count)
    {
        _tokens[(int)type] += count;
        if (QueueTokenEvents(Trigger.TokenMade, type, count))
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

            _tokens[(int)type]--;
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
