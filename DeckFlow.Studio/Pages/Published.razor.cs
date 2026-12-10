using DeckFlow.Studio.Services;

namespace DeckFlow.Studio.Pages;

/// <summary>Displays the read-only published artifact catalog.</summary>
public partial class Published
{
    private static readonly (string Key, string Label)[] Dimensions =
        [("archetype", "Archetype"), ("bracket", "Bracket"), ("card_category", "Card category")];

    private PublishedArtifactCatalogResult _result = new(null, false, []);
    private readonly HashSet<(string Dimension, string Value)> _selectedTags = [];
    private string _query = "";
    private PublishedArtifactSummary? _selected;
    private string? _body;
    private bool _loading;
    private bool _detailLoading;

    private IReadOnlyList<PublishedArtifactSummary> Filtered => PublishedArtifactFilter.Apply(_result.Items, _selectedTags, _query);

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => RefreshAsync();

    private async Task RefreshAsync()
    {
        _loading = true;
        _selected = null;
        _body = null;
        _result = await Catalog.ListAsync(CancellationToken.None);
        _selectedTags.Clear();
        _loading = false;
    }

    private IEnumerable<(string Value, int Count)> Tags(string dimension) => _result.Items
        .SelectMany(item => PublishedArtifactFilter.GetTags(item, dimension).Distinct(StringComparer.OrdinalIgnoreCase))
        .GroupBy(tag => tag, StringComparer.OrdinalIgnoreCase)
        .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
        .Select(group => (group.Key, group.Count()));

    private void Toggle(string dimension, string value)
    {
        if (!_selectedTags.Add((dimension, value)))
        {
            _selectedTags.Remove((dimension, value));
        }
    }

    private async Task SelectAsync(PublishedArtifactSummary item)
    {
        _selected = item;
        _body = null;
        _detailLoading = true;
        var body = await Catalog.GetBodyAsync(item.RelativePath, CancellationToken.None);
        if (ReferenceEquals(_selected, item))
        {
            _body = body;
            _detailLoading = false;
        }
    }

    private static bool SafeUrl(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
