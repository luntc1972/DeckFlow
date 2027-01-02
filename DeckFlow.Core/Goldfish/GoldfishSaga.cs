using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

internal enum GoldfishChapterAction { GrantTapMana, GrantLandActivation, SearchToBattlefield, CreateToken, CopyToken }

internal sealed record GoldfishSagaChapter(int Number, string Line, GoldfishChapterAction Action,
    Mana Mana = default, GoldfishLandActivation? Activation = null, CardType SearchType = default,
    IReadOnlyList<string>? PrintedCosts = null, GoldfishTokenType? Token = null);

/// <summary>Immutable ordered chapters of a standard Saga without read ahead.</summary>
internal sealed record GoldfishSaga(IReadOnlyList<GoldfishSagaChapter> Chapters, bool Land = true);
