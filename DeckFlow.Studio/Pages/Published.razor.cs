using DeckFlow.Studio.Services;
using Microsoft.JSInterop;

namespace DeckFlow.Studio.Pages;

/// <summary>Displays the read-only published artifact catalog.</summary>
public sealed partial class Published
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
    private readonly Dictionary<string, Task<string?>> _prompts = new(StringComparer.Ordinal);
    private bool _showPrompt;
    private bool _promptLoading;
    private string? _prompt;
    private string? _copyStatus;
    private int _copyVersion;

    private IReadOnlyList<PublishedArtifactSummary> Filtered => PublishedArtifactFilter.Apply(_result.Items, _selectedTags, _query);

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => RefreshAsync();

    private async Task RefreshAsync()
    {
        _loading = true;
        _selected = null;
        ShowNotes();
        _prompts.Clear();
        _body = null;
        _result = await Catalog.ListAsync(CancellationToken.None);
        _selectedTags.Clear();
        _loading = false;
    }

    private bool HasFilters => _selectedTags.Count > 0 || !string.IsNullOrWhiteSpace(_query);

    private string FilterSummary => string.Join("; ",
        Dimensions.SelectMany(dimension => _selectedTags
            .Where(tag => tag.Dimension == dimension.Key)
            .OrderBy(tag => tag.Value, StringComparer.OrdinalIgnoreCase)
            .Select(tag => $"{dimension.Label}: {tag.Value}"))
            .Concat(string.IsNullOrWhiteSpace(_query) ? [] : new[] { $"Search: {_query}" }));

    private void ClearFilters()
    {
        _selectedTags.Clear();
        _query = "";
    }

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
        ShowNotes();
        _body = null;
        _detailLoading = true;
        var body = await Catalog.GetBodyAsync(item.RelativePath, CancellationToken.None);
        if (ReferenceEquals(_selected, item))
        {
            _body = body;
            _detailLoading = false;
        }
    }

    private void ShowNotes()
    {
        _showPrompt = false;
        _prompt = null;
        _promptLoading = false;
        _copyStatus = null;
        _copyVersion++;
    }

    private async Task ShowPromptAsync()
    {
        if (_selected is not { } item)
        {
            return;
        }

        _showPrompt = true;
        _promptLoading = true;
        if (!_prompts.TryGetValue(item.RelativePath, out var pending))
        {
            pending = Catalog.GetPromptAsync(item, CancellationToken.None);
            _prompts.Add(item.RelativePath, pending);
        }

        var prompt = await pending;
        if (ReferenceEquals(_selected, item) && _showPrompt)
        {
            _prompt = prompt;
            _promptLoading = false;
        }
    }

    private async Task CopyPromptAsync()
    {
        if (_prompt is not { } prompt)
        {
            return;
        }

        var version = ++_copyVersion;
        string status;
        try
        {
            await JS.InvokeVoidAsync("navigator.clipboard.writeText", prompt);
            status = "Copied";
        }
        catch (JSException)
        {
            status = "Copy failed";
        }

        if (version != _copyVersion)
        {
            return;
        }

        _copyStatus = status;
        StateHasChanged();
        await Task.Delay(TimeSpan.FromSeconds(2));
        if (version == _copyVersion)
        {
            _copyStatus = null;
        }
    }

    private static bool SafeUrl(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
