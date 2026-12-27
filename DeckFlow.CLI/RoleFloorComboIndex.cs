using System.IO.Compression;
using System.Text.Json;
using DeckFlow.Core.Integration;
using DeckFlow.Core.CutLab;

namespace DeckFlow.CLI;

/// <summary>Provides access to Commander Spellbook bulk variants for a deck.</summary>
internal sealed class RoleFloorComboIndex
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly Dictionary<string, List<Variant>> _variantsByAnchor = new(CutLabCardNames.Comparer);

    private RoleFloorComboIndex(IReadOnlyList<Variant> variants, string? sourceTimestamp)
    {
        Count = variants.Count;
        SourceTimestamp = sourceTimestamp;

        var frequency = new Dictionary<string, int>(CutLabCardNames.Comparer);
        foreach (Variant variant in variants)
        {
            foreach (string name in variant.CardKeys)
            {
                frequency[name] = frequency.GetValueOrDefault(name) + 1;
            }
        }

        foreach (Variant variant in variants)
        {
            string anchor = variant.CardKeys.MinBy(name => frequency[name])!;
            if (!_variantsByAnchor.TryGetValue(anchor, out List<Variant>? anchored))
            {
                anchored = [];
                _variantsByAnchor.Add(anchor, anchored);
            }

            anchored.Add(variant);
        }
    }

    /// <summary>Gets the number of indexed variants.</summary>
    public int Count { get; }

    /// <summary>Gets the timestamp from the bulk file, when available.</summary>
    public string? SourceTimestamp { get; }

    /// <summary>Loads a Commander Spellbook bulk file.</summary>
    public static async Task<RoleFloorComboIndex> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var file = File.OpenRead(path);
        bool gzip = file.ReadByte() == 0x1f && file.ReadByte() == 0x8b;
        file.Position = 0;
        await using var compressed = gzip ? new GZipStream(file, CompressionMode.Decompress, leaveOpen: true) : null;
        BulkFile? bulk = await JsonSerializer.DeserializeAsync<BulkFile>(
            (Stream?)compressed ?? file, JsonOptions, cancellationToken).ConfigureAwait(false);

        var variants = new List<Variant>();
        foreach (BulkVariant source in bulk?.Variants ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (source.Status is not ("OK" or "E") || source.Requires is { Count: > 0 }
                || source.Uses is not { Count: > 0 } uses
                || uses.Any(use => string.IsNullOrWhiteSpace(use.Card?.Name)))
            {
                continue;
            }

            string[] results = (source.Produces ?? [])
                .Select(result => result.Feature?.Name)
                .OfType<string>()
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .ToArray();
            if (results.Length == 0)
            {
                continue;
            }

            string[] cardNames = uses.Select(use => use.Card!.Name!).ToArray();
            string[] cardKeys = cardNames.Select(CutLabCardNames.Normalize).Distinct(CutLabCardNames.Comparer).ToArray();
            string[] commanderKeys = uses.Where(use => use.MustBeCommander)
                .Select(use => CutLabCardNames.Normalize(use.Card!.Name!)).ToArray();
            variants.Add(new Variant(new SpellbookCombo(cardNames, results, string.Empty, source.Popularity),
                cardKeys, commanderKeys, variants.Count));
        }

        if (variants.Count == 0)
        {
            throw new InvalidDataException("Commander Spellbook bulk file contains no usable variants.");
        }

        return new RoleFloorComboIndex(variants, bulk?.Timestamp);
    }

    /// <summary>Finds indexed combos whose pieces are included in the deck.</summary>
    public IReadOnlyList<SpellbookCombo> FindIncluded(
        IReadOnlyCollection<string> deckCardNames,
        IReadOnlyCollection<string> commanderNames)
    {
        var commanders = commanderNames.Select(CutLabCardNames.Normalize).ToHashSet(CutLabCardNames.Comparer);
        var deck = deckCardNames.Select(CutLabCardNames.Normalize).ToHashSet(CutLabCardNames.Comparer);
        deck.UnionWith(commanders);

        var included = new List<Variant>();
        foreach (string name in deck)
        {
            if (!_variantsByAnchor.TryGetValue(name, out List<Variant>? candidates))
            {
                continue;
            }

            foreach (Variant variant in candidates)
            {
                if (variant.CardKeys.All(deck.Contains) && variant.CommanderKeys.All(commanders.Contains))
                {
                    included.Add(variant);
                }
            }
        }

        return included.OrderByDescending(variant => variant.Combo.Popularity)
            .ThenBy(variant => variant.SourceOrder)
            .Take(CommanderSpellbookService.MaxIncluded)
            .Select(variant => variant.Combo)
            .ToArray();
    }

    private sealed record Variant(SpellbookCombo Combo, string[] CardKeys, string[] CommanderKeys, int SourceOrder);

    private sealed class BulkFile
    {
        public string? Timestamp { get; init; }
        public List<BulkVariant>? Variants { get; init; }
    }

    private sealed class BulkVariant
    {
        public string? Status { get; init; }
        public int? Popularity { get; init; }
        public List<BulkCardUse>? Uses { get; init; }
        public List<BulkRequirement>? Requires { get; init; }
        public List<BulkResult>? Produces { get; init; }
    }

    private sealed class BulkCardUse
    {
        public BulkName? Card { get; init; }
        public bool MustBeCommander { get; init; }
    }

    private sealed class BulkRequirement { }

    private sealed class BulkResult
    {
        public BulkName? Feature { get; init; }
    }

    private sealed class BulkName
    {
        public string? Name { get; init; }
    }
}
