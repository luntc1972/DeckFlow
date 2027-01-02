using System.Collections.Frozen;
using System.Text.Json;
using static DeckFlow.Core.Goldfish.GoldfishCard;

namespace DeckFlow.Core.Goldfish;

/// <summary>A compiled artifact creature token shared by every rule that emits its exact id.</summary>
internal sealed class GoldfishScalingToken
{
    internal static FrozenDictionary<string, GoldfishScalingToken> All => Catalog.All;
    internal static string Digest => Catalog.Digest;

    // Building a profile must not initialize the catalog that is currently compiling it.
    private static class Catalog
    {
        internal static FrozenDictionary<string, GoldfishScalingToken> All { get; }
        internal static string Digest { get; }

        static Catalog()
        {
            const string resource = "scaling-token-types.json";
            var type = typeof(GoldfishScalingToken);
            using var stream = type.Assembly.GetManifestResourceStream(type, resource)
                ?? throw new InvalidDataException($"Missing embedded {resource}.");
            using var document = JsonDocument.Parse(stream);
            All = GoldfishCardRuleReader.CompileScalingTokens(document.RootElement);
            Digest = GoldfishCardRuleReader.Digest(document.RootElement);
        }
    }

    internal string Id { get; }
    internal GoldfishCard Card { get; }
    private CardType CountAnyOf { get; }

    internal GoldfishScalingToken(string id, IReadOnlyList<string> subtypes, ManaColor colors, CardType countAnyOf)
    {
        Id = id;
        CountAnyOf = countAnyOf;
        Card = new GoldfishCard
        {
            Name = string.Join(" ", subtypes),
            IsPermanent = true,
            IsCreature = true,
            Types = CardType.Creature | CardType.Artifact,
            Subtypes = subtypes,
            CreatureSubtypes = subtypes,
            PermanentColors = colors,
            CreatureColors = colors,
            Power = 0,
            Toughness = 0,
            ScalingToken = this,
        };
    }

    internal bool Counts(CardType types) => (types & CountAnyOf) != 0;

    public override string ToString() => Id;
}
