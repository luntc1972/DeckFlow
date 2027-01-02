namespace DeckFlow.Core.Goldfish;

internal enum GoldfishRewardKind { GainLife, Draw, TeamCounters, CreateToken }

internal sealed record GoldfishReward(GoldfishRewardKind Kind, int Count, int LifeLoss = 0, GoldfishTokenType? Token = null, string? Line = null);
