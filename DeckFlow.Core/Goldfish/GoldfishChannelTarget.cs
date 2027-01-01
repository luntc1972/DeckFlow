namespace DeckFlow.Core.Goldfish;

[Flags]
internal enum GoldfishChannelTarget
{
    Artifact = 1,
    Creature = 2,
    Enchantment = 4,
    Planeswalker = 8,
    NonbasicLand = 16,
}
